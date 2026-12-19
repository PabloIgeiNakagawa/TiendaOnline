using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.Usuarios.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Usuarios
{
    public class UsuarioQueryService : IUsuarioQueryService
    {
        private readonly TiendaContext _context;

        public UsuarioQueryService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<UsuarioPerfilDto?> ObtenerPerfil(int usuarioId, CancellationToken ct = default)
        {
            // El perfil solo muestra la dirección principal: se proyecta esa fila
            // en vez de bajar todas las direcciones del usuario.
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.UsuarioId == usuarioId)
                .Select(u => new
                {
                    u.UsuarioId,
                    u.Nombre,
                    u.Apellido,
                    u.Email,
                    u.Telefono,
                    u.FechaNacimiento,
                    u.FechaCreacion,
                    u.Activo,
                    u.UltimaFechaAlta,
                    u.UltimaFechaBaja,
                    DireccionPrincipal = u.Direcciones
                        .Where(d => d.EsPrincipal)
                        .Select(d => d.Calle + " " + d.Numero + ", " + d.Localidad)
                        .FirstOrDefault()
                })
                .FirstOrDefaultAsync(ct);

            if (usuario == null) return null;

            // Una sola pasada por los pedidos del usuario; las dos estadísticas se
            // computan en memoria (mismo patrón que ReportesService con columnas de
            // texto, y los pedidos de un usuario son una lista chiquita).
            var pedidos = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.UsuarioId == usuarioId)
                .Select(p => new
                {
                    p.Estado,
                    p.EstadoPago,
                    TotalItems = p.DetallesPedido.Sum(d => (decimal?)(d.Cantidad * d.PrecioUnitario)),
                    p.CostoEnvio
                })
                .ToListAsync(ct);

            return new UsuarioPerfilDto
            {
                UsuarioId = usuario.UsuarioId,
                Nombre = usuario.Nombre,
                Apellido = usuario.Apellido,
                Email = usuario.Email,
                Telefono = usuario.Telefono ?? string.Empty,
                Direccion = usuario.DireccionPrincipal ?? "Sin dirección",
                FechaNacimiento = usuario.FechaNacimiento,
                FechaCreacion = usuario.FechaCreacion,
                Activo = usuario.Activo,
                UltimaFechaAlta = usuario.UltimaFechaAlta,
                UltimaFechaBaja = usuario.UltimaFechaBaja,
                CantidadPedidos = pedidos.Count(p => p.Estado != EstadoPedido.Cancelado),
                // Dinero con la regla de la casa (misma que ReportesService):
                // solo pago Aprobado suma — un pedido Pendiente/Rechazado nunca
                // entró y uno Reembolsado ya volvió. El envío también lo pagó
                // (el top clientes del dashboard lo suma igual).
                TotalGastado = pedidos
                    .Where(p => p.EstadoPago == EstadoPago.Aprobado)
                    .Sum(p => (p.TotalItems ?? 0m) + p.CostoEnvio)
            };
        }

        public async Task<UsuarioResumenDto?> ObtenerUsuarioAsync(int usuarioId, CancellationToken ct = default)
        {
            // Proyección mínima: los dos forms del perfil solo necesitan
            // identidad — la entidad completa (hash, fechas, estado) no cruza.
            return await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.UsuarioId == usuarioId)
                .Select(u => new UsuarioResumenDto(u.UsuarioId, u.Nombre, u.Apellido, u.Telefono ?? string.Empty))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<PagedResult<UsuarioListadoDto>> ObtenerUsuariosPaginadosAsync(int pagina, int cantidad, string? buscar, string? rol, bool? activo, CancellationToken ct = default)
        {
            var query = _context.Usuarios.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(buscar))
                query = query.Where(u => u.Nombre.Contains(buscar) || u.Apellido.Contains(buscar) || u.Email.Contains(buscar));

            if (!string.IsNullOrEmpty(rol) && Enum.TryParse<Rol>(rol, out var rolEnum))
            {
                query = query.Where(u => u.Rol == rolEnum);
            }

            if (activo.HasValue)
                query = query.Where(u => u.Activo == activo.Value);

            var total = await query.CountAsync(ct);

            // La página y el tamaño llegan del query string: sin saneo, un
            // ?pagina=0 genera OFFSET negativo (500 en SQL Server) y un
            // ?cantidad=0 deja TotalPaginas sin base. Se acota a valores razonables.
            var paginaSegura = pagina <= 0 ? 1 : pagina;
            var cantidadSegura = cantidad <= 0 ? 10 : Math.Min(cantidad, 100);

            var items = await query
                .OrderBy(u => u.Apellido)
                .Skip(Paginacion.CalcularSkip(paginaSegura, cantidadSegura))
                .Take(cantidadSegura)
                .Select(u => new UsuarioListadoDto
                {
                    UsuarioId = u.UsuarioId,
                    NombreCompleto = $"{u.Nombre} {u.Apellido}",
                    Email = u.Email,
                    RolNombre = u.Rol.ToString(),
                    Activo = u.Activo
                })
                .ToListAsync(ct);

            return new PagedResult<UsuarioListadoDto>(items, total, paginaSegura, cantidadSegura);
        }

        public async Task<List<RepartidorResumenDto>> ObtenerRepartidoresActivosAsync(CancellationToken ct = default)
        {
            return await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Activo && u.Rol == Rol.Repartidor)
                .OrderBy(u => u.Apellido)
                .ThenBy(u => u.Nombre)
                .Select(u => new RepartidorResumenDto(u.UsuarioId, u.Nombre + " " + u.Apellido))
                .ToListAsync(ct);
        }
    }
}
