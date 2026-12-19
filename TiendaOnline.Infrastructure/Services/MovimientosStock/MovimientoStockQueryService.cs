using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.MovimientosStock.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.MovimientosStock
{
    public class MovimientoStockQueryService : IMovimientoStockQueryService
    {
        private readonly TiendaContext _context;

        public MovimientoStockQueryService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<PagedResult<MovimientosDto>> ObtenerMovimientosPaginadosAsync(MovimientoFiltrosDto filtros, CancellationToken ct = default)
        {
            var query = _context.MovimientosStock
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrEmpty(filtros.Busqueda))
            {
                query = query.Where(m => m.Producto.Nombre.Contains(filtros.Busqueda));
            }

            if (filtros.TipoMovimientoId.HasValue)
            {
                // La columna Tipo es texto en la BD (estados como texto): la
                // comparación es enum↔enum con la conversión del modelo; un cast
                // SQL sobre el texto no devuelve filas (y rompería en SQL Server).
                var tipoFiltro = (Domain.Entities.TipoMovimiento)filtros.TipoMovimientoId.Value;
                query = query.Where(m => m.Tipo == tipoFiltro);
            }

            if (filtros.Desde.HasValue)
            {
                query = query.Where(m => m.Fecha >= filtros.Desde.Value);
            }

            if (filtros.Hasta.HasValue)
            {
                // Le sumamos un día o usamos la lógica de "menor a mañana" para incluir todo el día 'hasta'
                var fechaHasta = filtros.Hasta.Value.Date.AddDays(1);
                query = query.Where(m => m.Fecha < fechaHasta);
            }

            int totalElementos = await query.CountAsync(ct);

            // La página y el tamaño llegan del query string: sin saneo, un
            // ?pagina=0 genera OFFSET negativo (500 en SQL Server) y un tamaño 0
            // deja TotalPaginas sin base. Se acota a valores razonables.
            var pagina = filtros.Pagina <= 0 ? 1 : filtros.Pagina;
            var registrosPorPagina = filtros.RegistrosPorPagina <= 0 ? 20 : Math.Min(filtros.RegistrosPorPagina, 100);

            var items = await query
                .OrderByDescending(m => m.Fecha)
                .Skip(Paginacion.CalcularSkip(pagina, registrosPorPagina))
                .Take(registrosPorPagina)
                .Select(m => new
                {
                    m.MovimientoStockId,
                    ProductoNombre = m.Producto.Nombre,
                    m.Producto.ImagenUrl,
                    m.Cantidad,
                    m.Tipo,
                    m.Fecha,
                    m.Observaciones,
                    m.PedidoId
                })
                .ToListAsync(ct);

            var resultado = items.Select(m => new MovimientosDto
            {
                MovimientoId = m.MovimientoStockId,
                ProductoNombre = m.ProductoNombre,
                ImagenUrl = m.ImagenUrl,
                Cantidad = m.Cantidad,
                TipoMovimientoId = (int)m.Tipo,
                Fecha = m.Fecha,
                Observaciones = m.Observaciones,
                PedidoId = m.PedidoId
            }).ToList();

            return new PagedResult<MovimientosDto>(resultado, totalElementos, pagina, registrosPorPagina);
        }

        public async Task<IEnumerable<TipoMovimientoDto>> ObtenerTiposMovimientoAsync(CancellationToken ct = default)
        {
            var tipos = Enum.GetValues(typeof(Domain.Entities.TipoMovimiento))
                            .Cast<Domain.Entities.TipoMovimiento>()
                            .Select(t => new TipoMovimientoDto
                            {
                                Id = (int)t,
                                Nombre = t.ToString()
                            })
                            .ToList();

            return await Task.FromResult(tipos);
        }

        // DATOS PARA EL FORM DE DEVOLUCIÓN DEL PANEL: los productos del pedido con
        // lo comprado y lo ya devuelto por producto (devuelta = suma de los
        // movimientos de tipo Devolucion, el único camino que suma stock con
        // traza). Pedido inexistente → null: el controller lo traduce a aviso.
        public async Task<DatosDevolucionDto?> ObtenerDatosDeDevolucionAsync(int pedidoId, CancellationToken ct = default)
        {
            // Proyección directa: el form de devolución solo necesita identidad,
            // estado y los ítems; no hace falta materializar el pedido completo.
            var pedido = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == pedidoId)
                .Select(p => new
                {
                    p.PedidoId,
                    p.Estado,
                    ClienteNombre = p.Usuario == null
                        ? null
                        : (p.Usuario.Nombre + " " + p.Usuario.Apellido).Trim(),
                    Items = p.DetallesPedido
                        .Where(dp => dp.Producto != null)
                        .Select(dp => new
                        {
                            dp.ProductoId,
                            ProductoNombre = dp.Producto.Nombre,
                            CantidadComprada = dp.Cantidad
                        })
                        .ToList()
                })
                .FirstOrDefaultAsync(ct);

            if (pedido == null) return null;

            var devueltas = await _context.MovimientosStock
                .AsNoTracking()
                .Where(m => m.Tipo == TipoMovimiento.Devolucion && m.PedidoId == pedidoId)
                .GroupBy(m => m.ProductoId)
                .Select(g => new { ProductoId = g.Key, Cantidad = g.Sum(m => m.Cantidad) })
                .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, ct);

            return new DatosDevolucionDto
            {
                PedidoId = pedido.PedidoId,
                Estado = pedido.Estado,
                ClienteNombre = pedido.ClienteNombre,
                AdmiteDevolucion = pedido.Estado is EstadoPedido.Enviado or EstadoPedido.Entregado,
                Items = pedido.Items
                    .Select(i => new ItemDevolucionDto
                    {
                        ProductoId = i.ProductoId,
                        ProductoNombre = i.ProductoNombre,
                        CantidadComprada = i.CantidadComprada,
                        CantidadDevuelta = devueltas.GetValueOrDefault(i.ProductoId)
                    })
                    .ToList()
            };
        }
    }
}
