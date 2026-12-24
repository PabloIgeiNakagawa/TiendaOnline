using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.Pedidos.Queries;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Pedidos
{
    public class PedidoQueryService : IPedidoQueryService
    {
        private readonly TiendaContext _context;

        public PedidoQueryService(TiendaContext context)
        {
            _context = context;
        }

        private static string? FormatearDireccionEnvio(
            bool esEnvioADomicilio,
            string? calle,
            string? numero,
            string? piso,
            string? departamento,
            string? localidad,
            string? provincia)
        {
            if (!esEnvioADomicilio) return null;

            // Sin ruido: solo se muestran las partes que el cliente cargó.
            var calleYNumero = $"{calle ?? ""} {numero ?? ""}".Trim();
            var pisoDepto = $"{piso} {departamento}".Trim();
            var ciudad = $"{localidad ?? ""}, {provincia ?? ""}".Trim(new[] { ' ', ',' });

            var partes = new[] { calleYNumero, pisoDepto, ciudad }.Where(x => !string.IsNullOrWhiteSpace(x));
            return string.Join(", ", partes);
        }

        public async Task<List<PedidoListadoUsuarioDto>> ObtenerPedidosDeUsuarioAsync(int id, CancellationToken ct)
        {
            // El SQL solo entrega las columnas de estado ya convertidas a texto
            // ('Enviado'); el cast al int del DTO ocurre en memoria después del
            // fetch: un cast SQL sobre la columna convertida entrega 0 o rompe.
            var filas = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.UsuarioId == id)
                .Select(p => new
                {
                    p.PedidoId,
                    p.FechaPedido,
                    p.FechaEnvio,
                    p.FechaEntrega,
                    p.FechaCancelado,
                    Estado = p.Estado,
                    EstadoPago = p.EstadoPago,
                    MetodoPago = p.MetodoPago,
                    p.ComprobanteUrl,
                    Total = p.DetallesPedido.Sum(d => d.PrecioUnitario * d.Cantidad) + p.CostoEnvio,
                    CantidadItems = p.DetallesPedido.Sum(d => d.Cantidad),

                    Productos = p.DetallesPedido
                                .Select(d => new PedidoProductoListadoDto(d.Producto.Nombre, d.Producto.ImagenUrl, d.Cantidad))
                                .ToList()
                })
                .ToListAsync(ct);

            return filas.Select(f => new PedidoListadoUsuarioDto
            {
                PedidoId = f.PedidoId,
                FechaPedido = f.FechaPedido,
                FechaEnvio = f.FechaEnvio,
                FechaEntrega = f.FechaEntrega,
                FechaCancelado = f.FechaCancelado,
                EstadoId = (int)f.Estado,
                EstadoPagoId = (int)f.EstadoPago,
                MetodoPagoId = (int)f.MetodoPago,
                ComprobanteUrl = f.ComprobanteUrl,
                Total = f.Total,
                CantidadItems = f.CantidadItems,

                Productos = f.Productos
            }).ToList();
        }

        public async Task<PedidoDetallesDto?> ObtenerPedidoConDetallesAsync(int id, CancellationToken ct)
        {
            var pedido = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == id)
                .Select(p => new
                {
                    p.PedidoId,
                    p.FechaPedido,
                    p.FechaEnPreparacion,
                    p.FechaEnvio,
                    p.FechaEntrega,
                    p.FechaCancelado,
                    Estado = p.Estado,
                    EstadoPago = p.EstadoPago,
                    MetodoPago = p.MetodoPago,

                    UsuarioId = p.Usuario.UsuarioId,
                    UsuarioNombre = p.Usuario.Nombre,
                    UsuarioEmail = p.Usuario.Email,
                    UsuarioTelefono = p.Usuario.Telefono,

                    p.EsEnvioADomicilio,
                    p.EnvioCalle,
                    p.EnvioNumero,
                    p.EnvioPiso,
                    p.EnvioDepartamento,
                    p.EnvioLocalidad,
                    p.EnvioProvincia,
                    Observaciones = p.EnvioObservaciones,


                    Items = p.DetallesPedido.Select(d => new
                    {
                        d.Producto.Nombre,
                        d.Producto.ImagenUrl,
                        d.Cantidad,
                        d.PrecioUnitario
                    }).ToList(),

                    // Reparto
                    RepartidorId = p.RepartidorId,
                    RepartidorNombre = p.Repartidor != null
                        ? p.Repartidor.Nombre + " " + p.Repartidor.Apellido
                        : null,

                    p.TransaccionPagoId,
                    p.ComprobanteUrl,
                    p.FechaComprobante,
                    p.CostoEnvio
                })
                .FirstOrDefaultAsync(ct);

            if (pedido == null) return null;

            return new PedidoDetallesDto
            {
                PedidoId = pedido.PedidoId,
                FechaPedido = pedido.FechaPedido,
                FechaEnPreparacion = pedido.FechaEnPreparacion,
                FechaEnvio = pedido.FechaEnvio,
                FechaEntrega = pedido.FechaEntrega,
                FechaCancelado = pedido.FechaCancelado,
                EstadoId = (int)pedido.Estado,
                EstadoPagoId = (int)pedido.EstadoPago,
                MetodoPagoId = (int)pedido.MetodoPago,

                UsuarioId = pedido.UsuarioId,
                UsuarioNombre = pedido.UsuarioNombre,
                UsuarioEmail = pedido.UsuarioEmail,
                UsuarioTelefono = pedido.UsuarioTelefono,

                DireccionCompleta = FormatearDireccionEnvio(
                    pedido.EsEnvioADomicilio,
                    pedido.EnvioCalle,
                    pedido.EnvioNumero,
                    pedido.EnvioPiso,
                    pedido.EnvioDepartamento,
                    pedido.EnvioLocalidad,
                    pedido.EnvioProvincia),
                Observaciones = pedido.Observaciones,

                RepartidorId = pedido.RepartidorId,
                RepartidorNombre = pedido.RepartidorNombre,

                Items = pedido.Items.Select(i => new PedidoItemDto
                {
                    ProductoNombre = i.Nombre,
                    ProductoImagenUrl = i.ImagenUrl,
                    Cantidad = i.Cantidad,
                    PrecioUnitario = i.PrecioUnitario
                }).ToList(),

                TransaccionPagoId = pedido.TransaccionPagoId,
                ComprobanteUrl = pedido.ComprobanteUrl,
                FechaComprobante = pedido.FechaComprobante,
                CostoEnvio = pedido.CostoEnvio
            };
        }

        public async Task<PedidoEstadoDto?> ObtenerEstadoPedidoAsync(int pedidoId, CancellationToken ct)
        {
            // Los enums viajan como texto: la proyección los lee y el cast al int
            // ocurre en memoria, después del fetch.
            var fila = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == pedidoId)
                .Select(p => new { p.Estado, p.EstadoPago })
                .FirstOrDefaultAsync(ct);

            return fila == null
                ? null
                : new PedidoEstadoDto((int)fila.Estado, (int)fila.EstadoPago);
        }

        public async Task<ComprobantePedidoDto?> ObtenerComprobanteDtoAsync(int pedidoId, CancellationToken ct)
        {
            var pedido = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == pedidoId)
                .Select(p => new
                {
                    p.PedidoId,
                    p.FechaPedido,
                    p.CostoEnvio,
                    UsuarioNombre = p.Usuario.Nombre + " " + p.Usuario.Apellido,
                    UsuarioEmail = p.Usuario.Email,
                    UsuarioTelefono = p.Usuario.Telefono,
                    p.EsEnvioADomicilio,
                    p.EnvioCalle,
                    p.EnvioNumero,
                    p.EnvioPiso,
                    p.EnvioDepartamento,
                    p.EnvioLocalidad,
                    p.EnvioProvincia,
                    MetodoPago = p.MetodoPago,
                    EstadoPago = p.EstadoPago,
                    p.TransaccionPagoId,
                    Items = p.DetallesPedido.Select(d => new
                    {
                        d.Producto.Nombre,
                        d.Cantidad,
                        d.PrecioUnitario,
                        Subtotal = d.Cantidad * d.PrecioUnitario
                    }).ToList(),
                    Subtotal = p.DetallesPedido.Sum(d => d.Cantidad * d.PrecioUnitario)
                })
                .FirstOrDefaultAsync(ct);

            if (pedido == null) return null;

            var total = pedido.Subtotal + pedido.CostoEnvio;
            var numeroComprobante = $"CI-0001-{pedido.PedidoId:D6}";

            return new ComprobantePedidoDto(
                pedido.PedidoId,
                numeroComprobante,
                DateTime.Now,
                pedido.UsuarioNombre,
                pedido.UsuarioEmail,
                pedido.UsuarioTelefono ?? "N/A",
                FormatearDireccionEnvio(
                    pedido.EsEnvioADomicilio,
                    pedido.EnvioCalle,
                    pedido.EnvioNumero,
                    pedido.EnvioPiso,
                    pedido.EnvioDepartamento,
                    pedido.EnvioLocalidad,
                    pedido.EnvioProvincia),
                MetodoPagoLegible.Nombre(pedido.MetodoPago),
                (int)pedido.EstadoPago,
                pedido.TransaccionPagoId,
                pedido.Items.Select(i => new ComprobanteItemDto(i.Nombre, i.Cantidad, i.PrecioUnitario, i.Subtotal)).ToList(),
                pedido.Subtotal,
                pedido.CostoEnvio,
                total
            );
        }

        public async Task<PagedResult<PedidoListadoDto>> ObtenerPedidosPaginadosAsync(PedidosFiltroDto filtros, CancellationToken ct)
        {
            var query = AplicarFiltrosDeListado(_context.Pedidos.AsNoTracking().AsQueryable(), filtros);

            var total = await query.CountAsync(ct);

            // Mismo saneo del catálogo: la página y el tamaño vienen del query
            // string y un valor no positivo rompe el OFFSET (500).
            var pagina = filtros.Pagina <= 0 ? 1 : filtros.Pagina;
            var cantidad = filtros.Cantidad <= 0 ? 10 : Math.Min(filtros.Cantidad, 100);

            var filas = await ProyectarListado(query
                .OrderByDescending(p => p.FechaPedido)
                .Skip(Paginacion.CalcularSkip(pagina, cantidad))
                .Take(cantidad))
                .ToListAsync(ct);

            return new PagedResult<PedidoListadoDto>(MapearListado(filas), total, pagina, cantidad);
        }

        public async Task<List<PedidoListadoDto>> ObtenerPedidosParaExportarAsync(PedidosFiltroDto filtros, CancellationToken ct)
        {
            var query = AplicarFiltrosDeListado(_context.Pedidos.AsNoTracking().AsQueryable(), filtros);

            var filas = await ProyectarListado(query.OrderByDescending(p => p.FechaPedido)).ToListAsync(ct);
            return MapearListado(filas);
        }

        /// <summary>
        /// Proyección común del Listado (paginado y export). Estado, EstadoPago y
        /// MetodoPago viajan como texto; su cast al int ocurre en memoria en
        /// <see cref="MapearListado"/>: un CAST SQL sobre la columna convertida
        /// devolvería 0 en SQLite y rompería en SQL Server.
        /// </summary>
        private static IQueryable<FilaListadoDePedido> ProyectarListado(IQueryable<Pedido> query)
        {
            return query.Select(p => new FilaListadoDePedido(
                p.PedidoId,
                $"{p.Usuario.Nombre} {p.Usuario.Apellido}",
                p.Usuario.Email,
                p.FechaPedido,
                p.FechaEntrega,
                p.Estado,
                p.EstadoPago,
                p.MetodoPago,
                p.ComprobanteUrl != null,
                p.DetallesPedido.Sum(d => d.PrecioUnitario * d.Cantidad) + p.CostoEnvio));
        }

        private static List<PedidoListadoDto> MapearListado(IEnumerable<FilaListadoDePedido> filas)
        {
            return filas.Select(f => new PedidoListadoDto
            {
                PedidoId = f.PedidoId,
                NombreCliente = f.NombreCliente,
                EmailCliente = f.Email,
                FechaPedido = f.FechaPedido,
                FechaEntrega = f.FechaEntrega,
                EstadoId = (int)f.Estado,
                EstadoPagoId = (int)f.EstadoPago,
                MetodoPagoId = (int)f.MetodoPago,
                TieneComprobante = f.TieneComprobante,
                Total = f.Total
            }).ToList();
        }

        private sealed record FilaListadoDePedido(
            int PedidoId,
            string NombreCliente,
            string Email,
            DateTime FechaPedido,
            DateTime? FechaEntrega,
            EstadoPedido Estado,
            EstadoPago EstadoPago,
            MetodoPago MetodoPago,
            bool TieneComprobante,
            decimal Total);

        private static IQueryable<Domain.Entities.Pedido> AplicarFiltrosDeListado(IQueryable<Domain.Entities.Pedido> query, PedidosFiltroDto filtros)
        {
            if (!string.IsNullOrEmpty(filtros.Busqueda))
            {
                query = query.Where(p => p.PedidoId.ToString().Contains(filtros.Busqueda) ||
                                         p.Usuario.Nombre.Contains(filtros.Busqueda) ||
                                         p.Usuario.Apellido.Contains(filtros.Busqueda));
            }

            // El valor del filtro nace como int y pasa a enum antes de comparar: la
            // comparación enum↔columna usa la conversión a texto del modelo; un cast
            // SQL sobre la columna ya convertida no devuelve nada (o rompe en SQL Server).
            if (filtros.EstadoId.HasValue)
            {
                var estadoFiltro = (Domain.Entities.EstadoPedido)filtros.EstadoId.Value;
                query = query.Where(p => p.Estado == estadoFiltro);
            }

            if (filtros.EstadoPagoId.HasValue)
            {
                var estadoPagoFiltro = (Domain.Entities.EstadoPago)filtros.EstadoPagoId.Value;
                query = query.Where(p => p.EstadoPago == estadoPagoFiltro);
            }
            if (filtros.Desde.HasValue) query = query.Where(p => p.FechaPedido >= filtros.Desde.Value);
            // El día "Hasta" es inclusivo: comparar contra la medianoche dejaba afuera
            // los pedidos del propio día elegido en el filtro.
            if (filtros.Hasta.HasValue) query = query.Where(p => p.FechaPedido < filtros.Hasta.Value.AddDays(1));

            if (filtros.MontoMin.HasValue || filtros.MontoMax.HasValue)
            {
                // Proyectamos el total una sola vez para no repetir el cálculo del Sum
                var qMonto = query.Select(p => new
                {
                    p,
                    Total = p.DetallesPedido.Sum(d => d.PrecioUnitario * d.Cantidad) + p.CostoEnvio
                });

                if (filtros.MontoMin.HasValue)
                    qMonto = qMonto.Where(x => x.Total >= filtros.MontoMin.Value);

                if (filtros.MontoMax.HasValue)
                    qMonto = qMonto.Where(x => x.Total <= filtros.MontoMax.Value);

                query = qMonto.Select(x => x.p);
            }

            return query;
        }

        // La cola del reparto: pedidos en camino (Enviado) e historial de las últimas
        // 24 h (Entregado). Columnas de lo que necesita la entrega — cliente,
        // contacto, dirección y observación; el resto del pedido es del dueño.
        public async Task<List<PedidoRepartoDto>> ObtenerPedidosEnviadosAsync(CancellationToken ct)
        {
            var pedidos = _context.Pedidos
                .AsNoTracking()
                .Where(p => p.Estado == Domain.Entities.EstadoPedido.Enviado)
                .OrderBy(p => p.FechaPedido); // los más viejos primero: primera salida de la cola

            var filas = await FilaDeReparto(pedidos).ToListAsync(ct);
            return filas.Select(MapearReparto).ToList();
        }

        public async Task<List<PedidoRepartoDto>> ObtenerPedidosEntregadosUltimoDiaAsync(CancellationToken ct)
        {
            var desde = DateTime.Now.AddDays(-1);

            var pedidos = _context.Pedidos
                .AsNoTracking()
                .Where(p => p.Estado == Domain.Entities.EstadoPedido.Entregado && p.FechaEntrega >= desde)
                .OrderByDescending(p => p.FechaEntrega);

            var filas = await FilaDeReparto(pedidos).ToListAsync(ct);
            return filas.Select(MapearReparto).ToList();
        }

        // Proyección intermedia: las columnas de la entrega sin materializar el
        // pedido completo. La dirección se arma en memoria con esas columnas.
        private sealed class FilaDeRepartoProyectada
        {
            public int PedidoId { get; set; }
            public DateTime FechaPedido { get; set; }
            public DateTime? FechaEnvio { get; set; }
            public DateTime? FechaEntrega { get; set; }
            public string NombreCliente { get; set; } = string.Empty;
            public string? Telefono { get; set; }
            public bool EsEnvioADomicilio { get; set; }
            public string? EnvioCalle { get; set; }
            public string? EnvioNumero { get; set; }
            public string? EnvioPiso { get; set; }
            public string? EnvioDepartamento { get; set; }
            public string? EnvioLocalidad { get; set; }
            public string? EnvioProvincia { get; set; }
            public string? Observaciones { get; set; }
            public int CantidadItems { get; set; }
            public int? RepartidorId { get; set; }
            public string? RepartidorNombre { get; set; }
            public List<PedidoProductoListadoDto> Productos { get; set; } = new();
        }

        private IQueryable<FilaDeRepartoProyectada> FilaDeReparto(IQueryable<Domain.Entities.Pedido> pedidos)
        {
            return pedidos.Select(p => new FilaDeRepartoProyectada
            {
                PedidoId = p.PedidoId,
                FechaPedido = p.FechaPedido,
                FechaEnvio = p.FechaEnvio,
                FechaEntrega = p.FechaEntrega,
                NombreCliente = p.Usuario.Nombre + " " + p.Usuario.Apellido,
                Telefono = p.Usuario.Telefono,
                EsEnvioADomicilio = p.EsEnvioADomicilio,
                EnvioCalle = p.EnvioCalle,
                EnvioNumero = p.EnvioNumero,
                EnvioPiso = p.EnvioPiso,
                EnvioDepartamento = p.EnvioDepartamento,
                EnvioLocalidad = p.EnvioLocalidad,
                EnvioProvincia = p.EnvioProvincia,
                Observaciones = p.EnvioObservaciones,
                CantidadItems = p.DetallesPedido.Sum(d => d.Cantidad),
                RepartidorId = p.RepartidorId,
                RepartidorNombre = p.Repartidor != null
                    ? p.Repartidor.Nombre + " " + p.Repartidor.Apellido
                    : null,

                Productos = p.DetallesPedido
                                .Select(d => new PedidoProductoListadoDto(d.Producto.Nombre, d.Producto.ImagenUrl, d.Cantidad))
                                .ToList()
            });
        }

        private static PedidoRepartoDto MapearReparto(FilaDeRepartoProyectada f)
        {
            return new PedidoRepartoDto
            {
                PedidoId = f.PedidoId,
                FechaPedido = f.FechaPedido,
                FechaEnvio = f.FechaEnvio,
                FechaEntrega = f.FechaEntrega,
                NombreCliente = f.NombreCliente,
                Telefono = f.Telefono,
                EsEnvioADomicilio = f.EsEnvioADomicilio,
                DireccionCompleta = FormatearDireccionEnvio(
                    f.EsEnvioADomicilio,
                    f.EnvioCalle,
                    f.EnvioNumero,
                    f.EnvioPiso,
                    f.EnvioDepartamento,
                    f.EnvioLocalidad,
                    f.EnvioProvincia),
                Observaciones = f.Observaciones,
                CantidadItems = f.CantidadItems,
                RepartidorId = f.RepartidorId,
                RepartidorNombre = f.RepartidorNombre,
                Productos = f.Productos
            };
        }

        public async Task<UbicacionRepartidorDto?> ObtenerUbicacionRepartidorAsync(int pedidoId, CancellationToken ct)
        {
            // Solo se comparte la posición mientras el pedido está en camino: un
            // pedido entregado o cancelado ya no necesita el punto del repartidor.
            // Pedido y última posición se resuelven en una sola consulta: el detalle
            // la pollea cada 30 s mientras el envío está en la calle.
            var fila = await (from p in _context.Pedidos.AsNoTracking()
                              join u in _context.UbicacionesRepartidor.AsNoTracking()
                                  on p.RepartidorId equals u.UsuarioId
                              where p.PedidoId == pedidoId && p.Estado == Domain.Entities.EstadoPedido.Enviado
                              select new
                              {
                                  RepartidorNombre = p.Repartidor != null
                                      ? p.Repartidor.Nombre + " " + p.Repartidor.Apellido
                                      : null,
                                  u.Latitud,
                                  u.Longitud,
                                  u.PrecisionMetros,
                                  u.ActualizadoEn
                              })
                .FirstOrDefaultAsync(ct);

            if (fila == null) return null;

            return new UbicacionRepartidorDto(
                fila.RepartidorNombre ?? string.Empty,
                fila.Latitud,
                fila.Longitud,
                fila.PrecisionMetros,
                Math.Max(0, (int)(DateTime.Now - fila.ActualizadoEn).TotalSeconds));
        }

        public async Task<InstruccionesTransferenciaDto?> ObtenerInstruccionesTransferenciaAsync(int pedidoId, CancellationToken ct)
        {
            // AsNoTracking + anon-type: EstaVencido() es lógica en memoria, se evalúa acá abajo
            var pedido = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == pedidoId)
                .Select(p => new
                {
                    p.PedidoId,
                    p.FechaPedido,
                    p.Estado,
                    p.EstadoPago,
                    MetodoPago = p.MetodoPago,
                    p.ComprobanteUrl,
                    p.MontoConTarjetaRegalo,
                    Total = p.DetallesPedido.Sum(d => d.PrecioUnitario * d.Cantidad) + p.CostoEnvio
                })
                .FirstOrDefaultAsync(ct);

            if (pedido == null) return null;

            var vencido = pedido.EstadoPago != Domain.Entities.EstadoPago.Aprobado
                && pedido.FechaPedido.Add(Domain.Entities.Pedido.TiempoMaximoPagoPendiente) <= DateTime.Now;

            return new InstruccionesTransferenciaDto
            {
                PedidoId = pedido.PedidoId,
                Total = pedido.Total,
                MontoConTarjetaRegalo = pedido.MontoConTarjetaRegalo,
                ComprobanteUrl = pedido.ComprobanteUrl,
                Vencido = vencido,
                PuedeSubirComprobante = pedido.Estado == Domain.Entities.EstadoPedido.Nuevo
                    && pedido.EstadoPago == Domain.Entities.EstadoPago.Pendiente
                    && pedido.MetodoPago == Domain.Entities.MetodoPago.Transferencia
                    && pedido.ComprobanteUrl == null
                    && !vencido
            };
        }
    }
}
