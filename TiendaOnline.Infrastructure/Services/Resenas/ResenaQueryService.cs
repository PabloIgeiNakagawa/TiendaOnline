using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Resenas.Common;
using TiendaOnline.Application.Resenas.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Resenas
{
    public class ResenaQueryService : IResenaQueryService
    {
        private readonly TiendaContext _context;

        public ResenaQueryService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<ResumenResenasDto> ObtenerResumenAsync(int productoId, CancellationToken ct = default)
        {
            var filas = await _context.ResenasProducto
                .AsNoTracking()
                .Where(r => r.ProductoId == productoId)
                .OrderByDescending(r => r.FechaCreacion)
                .ThenByDescending(r => r.ResenaProductoId)
                .Select(r => new
                {
                    r.ResenaProductoId,
                    r.Puntuacion,
                    r.Comentario,
                    r.FechaCreacion,
                    Nombre = r.Usuario!.Nombre,
                    Apellido = r.Usuario.Apellido
                })
                .ToListAsync(ct);

            // Promedio y total en memoria sobre las mismas filas del listado:
            // una sola query por ficha y sin aritmética en SQL.
            var promedio = filas.Count == 0
                ? 0m
                : Math.Round(filas.Average(f => (decimal)f.Puntuacion), 1, MidpointRounding.AwayFromZero);

            var resenas = filas
                .Select(f => new ResenaDto(
                    f.ResenaProductoId,
                    AbreviarAutor(f.Nombre, f.Apellido),
                    f.Puntuacion,
                    f.Comentario,
                    f.FechaCreacion))
                .ToList();

            return new ResumenResenasDto(promedio, filas.Count, resenas);
        }

        public async Task<EstadoResenaUsuarioDto> ObtenerEstadoUsuarioAsync(int usuarioId, int productoId, CancellationToken ct = default)
        {
            var miResena = await _context.ResenasProducto
                .AsNoTracking()
                .Where(r => r.UsuarioId == usuarioId && r.ProductoId == productoId)
                .Select(r => new MiResenaDto(r.Puntuacion, r.Comentario))
                .FirstOrDefaultAsync(ct);

            // La misma condición del guard del command: compra entregada y
            // cobrada que incluya el producto (el usuario puede crear o editar).
            var puedeResenar = await _context.Pedidos
                .AsNoTracking()
                .AnyAsync(p => p.UsuarioId == usuarioId
                    && p.Estado == EstadoPedido.Entregado
                    && p.EstadoPago == EstadoPago.Aprobado
                    && p.DetallesPedido.Any(d => d.ProductoId == productoId), ct);

            return new EstadoResenaUsuarioDto(puedeResenar, miResena);
        }

        // Solo nombre + inicial del apellido: la ficha es pública y no necesita
        // identificar a la persona completa.
        private static string AbreviarAutor(string nombre, string apellido)
        {
            var nombreLimpio = nombre.Trim();
            if (string.IsNullOrEmpty(nombreLimpio))
                return "Cliente";

            var apellidoLimpio = apellido.Trim();
            return apellidoLimpio.Length == 0
                ? nombreLimpio
                : $"{nombreLimpio} {char.ToUpperInvariant(apellidoLimpio[0])}.";
        }
    }
}
