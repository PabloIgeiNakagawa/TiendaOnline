using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.Globalization;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Application.Reportes;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Reportes
{
    public class ReportesService : IReportesService
    {
        private readonly TiendaContext _context;
        private readonly IMemoryCache _cache;

        private const string ClaveCacheDashboard = "reportes:dashboard";
        private static readonly TimeSpan VigenciaDelDashboard = TimeSpan.FromSeconds(60);

        // El cache es opcional (el DI lo inyecta; los tests crean el service sin
        // él y quedan deterministas: cada instancia arma el suyo).
        public ReportesService(TiendaContext context, IMemoryCache? cache = null)
        {
            _context = context;
            _cache = cache ?? new MemoryCache(new MemoryCacheOptions());
        }

        public Task<DashboardDto> ObtenerDatosAsync(CancellationToken ct = default)
            => ObtenerDatosAsync(PeriodoReportes.Todo, ct);

        public async Task<DashboardDto> ObtenerDatosAsync(PeriodoReportes periodo, CancellationToken ct = default)
        {
            // El armado recorre los pedidos del negocio (promedio de preparación,
            // mapa calendario, stock inmovilizado...). Es la consulta más cara del
            // panel y su resultado no exige frescura al segundo: se guarda 60
            // segundos con una entrada por período, así F5 sobre F5 (o cambiar de
            // preset y volver) deja de repaginar la base completa.
            var clave = $"{ClaveCacheDashboard}:{periodo.Clave()}";
            return await _cache.GetOrCreateAsync(clave, async entrada =>
            {
                entrada.AbsoluteExpirationRelativeToNow = VigenciaDelDashboard;
                var ventana = VentanaReportes.Calcular(periodo, DateTime.Now);

                return new DashboardDto
                {
                    Periodo = periodo,
                    MetricasGenerales = await ObtenerMetricasGeneralesAsync(ventana, ct),
                    TopProductos = await ObtenerTopProductosAsync(10, ventana, ct),
                    TopClientes = await ObtenerTopClientesAsync(10, ventana, ct),
                    VentasPorCategoria = await ObtenerVentasPorCategoriaAsync(ventana, ct),
                    VentasPorMes = await ObtenerVentasPorMesAsync(ventana, ct),
                    EstadisticasPedidos = await ObtenerEstadisticasPedidosAsync(ventana, ct),
                    VentasPorMetodoDePago = await ObtenerVentasPorMetodoDePagoAsync(ventana, ct),
                    VentasPorDiaHora = await ObtenerVentasPorDiaHoraAsync(ventana, ct),
                    StockInmovilizado = await ObtenerStockInmovilizadoAsync(ct)
                };
            }) ?? new DashboardDto();
        }

        /// <summary>
        /// Ventana de fechas de un período del dashboard. En Todo no filtra
        /// (Filtrado = false): las consultas quedan como el dashboard histórico.
        /// En un preset la ventana arranca a las 00:00 (o día 1 del mes, en 12m)
        /// y cierra en "ahora"; la comparación es contra la ventana anterior de
        /// igual duración [Desde - duración, Desde).
        /// </summary>
        private readonly record struct VentanaReportes(
            PeriodoReportes Periodo,
            bool Filtrado,
            DateTime Desde,
            DateTime Hasta,
            DateTime DesdeAnterior,
            DateTime Ahora)
        {
            public static VentanaReportes Calcular(PeriodoReportes periodo, DateTime ahora)
            {
                if (periodo == PeriodoReportes.Todo)
                {
                    return new VentanaReportes(periodo, false, ahora, ahora, ahora, ahora);
                }

                var hoy = ahora.Date;
                var desde = periodo switch
                {
                    PeriodoReportes.UltimoDia => hoy,
                    PeriodoReportes.Ultimos3Dias => hoy.AddDays(-2),
                    PeriodoReportes.UltimaSemana => hoy.AddDays(-6),
                    PeriodoReportes.UltimoMes => hoy.AddDays(-29),
                    PeriodoReportes.Ultimos3Meses => hoy.AddDays(-89),
                    PeriodoReportes.Ultimos6Meses => hoy.AddDays(-179),
                    PeriodoReportes.Ultimos12Meses => new DateTime(hoy.Year, hoy.Month, 1).AddMonths(-11),
                    _ => hoy
                };

                var duracion = ahora - desde;
                return new VentanaReportes(periodo, true, desde, ahora, desde - duracion, ahora);
            }
        }

        private IQueryable<Pedido> PedidosEnVentana(VentanaReportes ventana)
        {
            IQueryable<Pedido> query = _context.Pedidos.AsNoTracking();
            if (ventana.Filtrado)
            {
                var desde = ventana.Desde;
                var hasta = ventana.Hasta;
                query = query.Where(p => p.FechaPedido >= desde && p.FechaPedido <= hasta);
            }

            return query;
        }

        private IQueryable<Pedido> PedidosAprobadosEnVentana(VentanaReportes ventana)
            => PedidosEnVentana(ventana).Where(p => p.EstadoPago == EstadoPago.Aprobado);

        private IQueryable<DetallePedido> DetallesAprobadosEnVentana(VentanaReportes ventana)
        {
            var query = _context.DetallesPedido
                .AsNoTracking()
                .Where(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado);

            if (ventana.Filtrado)
            {
                var desde = ventana.Desde;
                var hasta = ventana.Hasta;
                query = query.Where(dp => dp.Pedido.FechaPedido >= desde && dp.Pedido.FechaPedido <= hasta);
            }

            return query;
        }

        private async Task<MetricasGeneralesDto> ObtenerMetricasGeneralesAsync(VentanaReportes ventana, CancellationToken ct)
        {
            if (ventana.Filtrado)
            {
                return await ObtenerMetricasGeneralesDelPeriodoAsync(ventana, ct);
            }

            var fechaActual = ventana.Ahora;
            var inicioMesActual = new DateTime(fechaActual.Year, fechaActual.Month, 1);
            // Bordes exclusivos: "inicio del mes siguiente" en vez de "último
            // día del mes" — un corte <= último-día-00:00 dejaba fuera todos los
            // pedidos con horario de ese día.
            var inicioMesSiguiente = inicioMesActual.AddMonths(1);
            var inicioMesAnterior = inicioMesActual.AddMonths(-1);

            // Regla de la venta: solo pagos aprobados, y la venta es la plata REAL
            // cobrada = subtotal de ítems + costo de envío (MercadoPago cobra ambos
            // en el mismo pago; sumar solo ítems desentendería el total).
            //
            // Los agregados condicionales resuelven en una consulta lo que antes
            // eran seis: total, mes actual y mes anterior de los mismos datos.
            var ventas = await _context.DetallesPedido
                .AsNoTracking()
                .GroupBy(dp => 1)
                .Select(g => new
                {
                    Total = g.Sum(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado
                        ? dp.Cantidad * dp.PrecioUnitario
                        : 0m),
                    MesActual = g.Sum(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado
                        && dp.Pedido.FechaPedido >= inicioMesActual
                        && dp.Pedido.FechaPedido < inicioMesSiguiente
                        ? dp.Cantidad * dp.PrecioUnitario
                        : 0m),
                    MesAnterior = g.Sum(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado
                        && dp.Pedido.FechaPedido >= inicioMesAnterior
                        && dp.Pedido.FechaPedido < inicioMesActual
                        ? dp.Cantidad * dp.PrecioUnitario
                        : 0m)
                })
                .FirstOrDefaultAsync(ct);

            var pedidos = await _context.Pedidos
                .AsNoTracking()
                .GroupBy(p => 1)
                .Select(g => new
                {
                    Total = g.Count(),
                    MesActual = g.Count(p => p.FechaPedido >= inicioMesActual && p.FechaPedido < inicioMesSiguiente),
                    MesAnterior = g.Count(p => p.FechaPedido >= inicioMesAnterior && p.FechaPedido < inicioMesActual),
                    Cobrados = g.Count(p => p.EstadoPago == EstadoPago.Aprobado),
                    EnvioTotal = g.Sum(p => p.EstadoPago == EstadoPago.Aprobado ? p.CostoEnvio : 0m),
                    EnvioMesActual = g.Sum(p => p.EstadoPago == EstadoPago.Aprobado
                        && p.FechaPedido >= inicioMesActual
                        && p.FechaPedido < inicioMesSiguiente
                        ? p.CostoEnvio
                        : 0m),
                    EnvioMesAnterior = g.Sum(p => p.EstadoPago == EstadoPago.Aprobado
                        && p.FechaPedido >= inicioMesAnterior
                        && p.FechaPedido < inicioMesActual
                        ? p.CostoEnvio
                        : 0m)
                })
                .FirstOrDefaultAsync(ct);

            var clientes = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Rol == Rol.Usuario && u.Activo)
                .GroupBy(u => 1)
                .Select(g => new
                {
                    Total = g.Count(),
                    MesActual = g.Count(u => u.FechaCreacion >= inicioMesActual && u.FechaCreacion < inicioMesSiguiente),
                    MesAnterior = g.Count(u => u.FechaCreacion >= inicioMesAnterior && u.FechaCreacion < inicioMesActual)
                })
                .FirstOrDefaultAsync(ct);

            var productosBajoStock = await _context.Productos
                .AsNoTracking()
                .Where(p => p.Stock < 10 && p.Activo)
                .CountAsync(ct);

            var ventasTotales = (ventas?.Total ?? 0m) + (pedidos?.EnvioTotal ?? 0m);
            var ventasMesActual = (ventas?.MesActual ?? 0m) + (pedidos?.EnvioMesActual ?? 0m);
            var ventasMesAnterior = (ventas?.MesAnterior ?? 0m) + (pedidos?.EnvioMesAnterior ?? 0m);

            // El ticket promedio reparte la plata cobrada entre los pedidos QUE
            // PAGARON: incluir pendientes/rechazados en el divisor hundía el
            // número sin motivo.
            var pedidosCobrados = pedidos?.Cobrados ?? 0;
            var promedioVentaPorPedido = pedidosCobrados > 0 ? ventasTotales / pedidosCobrados : 0;

            var tiempoPromedioPreparacionHoras = await CalcularTiempoPromedioPreparacionAsync(ventana, ct);

            return new MetricasGeneralesDto
            {
                VentasTotales = ventasTotales,
                VentasMesActual = ventasMesActual,
                TotalPedidos = pedidos?.Total ?? 0,
                PedidosMesActual = pedidos?.MesActual ?? 0,
                TotalClientes = clientes?.Total ?? 0,
                ClientesMesActual = clientes?.MesActual ?? 0,
                ProductosBajoStock = productosBajoStock,
                PromedioVentaPorPedido = promedioVentaPorPedido,
                TiempoPromedioPreparacionHoras = tiempoPromedioPreparacionHoras,
                PorcentajeCambioVentas = CalcularPorcentajeCambio(ventasMesAnterior, ventasMesActual),
                PorcentajeCambioPedidos = CalcularPorcentajeCambio(pedidos?.MesAnterior ?? 0, pedidos?.MesActual ?? 0),
                PorcentajeCambioClientes = CalcularPorcentajeCambio(clientes?.MesAnterior ?? 0, clientes?.MesActual ?? 0)
            };
        }

        private async Task<MetricasGeneralesDto> ObtenerMetricasGeneralesDelPeriodoAsync(VentanaReportes ventana, CancellationToken ct)
        {
            var desde = ventana.Desde;
            var hasta = ventana.Hasta;
            var desdeAnterior = ventana.DesdeAnterior;

            var ventas = await _context.DetallesPedido
                .AsNoTracking()
                .GroupBy(dp => 1)
                .Select(g => new
                {
                    Periodo = g.Sum(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado
                        && dp.Pedido.FechaPedido >= desde
                        && dp.Pedido.FechaPedido <= hasta
                        ? dp.Cantidad * dp.PrecioUnitario
                        : 0m),
                    Anterior = g.Sum(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado
                        && dp.Pedido.FechaPedido >= desdeAnterior
                        && dp.Pedido.FechaPedido < desde
                        ? dp.Cantidad * dp.PrecioUnitario
                        : 0m)
                })
                .FirstOrDefaultAsync(ct);

            var pedidos = await _context.Pedidos
                .AsNoTracking()
                .GroupBy(p => 1)
                .Select(g => new
                {
                    Periodo = g.Count(p => p.FechaPedido >= desde && p.FechaPedido <= hasta),
                    Anterior = g.Count(p => p.FechaPedido >= desdeAnterior && p.FechaPedido < desde),
                    Cobrados = g.Count(p => p.EstadoPago == EstadoPago.Aprobado
                        && p.FechaPedido >= desde
                        && p.FechaPedido <= hasta),
                    EnvioPeriodo = g.Sum(p => p.EstadoPago == EstadoPago.Aprobado
                        && p.FechaPedido >= desde
                        && p.FechaPedido <= hasta
                        ? p.CostoEnvio
                        : 0m),
                    EnvioAnterior = g.Sum(p => p.EstadoPago == EstadoPago.Aprobado
                        && p.FechaPedido >= desdeAnterior
                        && p.FechaPedido < desde
                        ? p.CostoEnvio
                        : 0m)
                })
                .FirstOrDefaultAsync(ct);

            var clientes = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Rol == Rol.Usuario && u.Activo)
                .GroupBy(u => 1)
                .Select(g => new
                {
                    Total = g.Count(),
                    Periodo = g.Count(u => u.FechaCreacion >= desde && u.FechaCreacion <= hasta),
                    Anterior = g.Count(u => u.FechaCreacion >= desdeAnterior && u.FechaCreacion < desde)
                })
                .FirstOrDefaultAsync(ct);

            var productosBajoStock = await _context.Productos
                .AsNoTracking()
                .Where(p => p.Stock < 10 && p.Activo)
                .CountAsync(ct);

            var ventasPeriodo = (ventas?.Periodo ?? 0m) + (pedidos?.EnvioPeriodo ?? 0m);
            var ventasAnterior = (ventas?.Anterior ?? 0m) + (pedidos?.EnvioAnterior ?? 0m);
            var pedidosPeriodo = pedidos?.Periodo ?? 0;
            var pedidosAnterior = pedidos?.Anterior ?? 0;
            var cobradosPeriodo = pedidos?.Cobrados ?? 0;

            var tiempoPromedioPreparacionHoras = await CalcularTiempoPromedioPreparacionAsync(ventana, ct);

            return new MetricasGeneralesDto
            {
                VentasTotales = ventasPeriodo,
                VentasMesActual = ventasPeriodo,
                TotalPedidos = pedidosPeriodo,
                PedidosMesActual = pedidosPeriodo,
                TotalClientes = clientes?.Total ?? 0,
                ClientesMesActual = clientes?.Periodo ?? 0,
                ProductosBajoStock = productosBajoStock,
                PromedioVentaPorPedido = cobradosPeriodo > 0 ? ventasPeriodo / cobradosPeriodo : 0,
                TiempoPromedioPreparacionHoras = tiempoPromedioPreparacionHoras,
                PorcentajeCambioVentas = CalcularPorcentajeCambio(ventasAnterior, ventasPeriodo),
                PorcentajeCambioPedidos = CalcularPorcentajeCambio(pedidosAnterior, pedidosPeriodo),
                PorcentajeCambioClientes = CalcularPorcentajeCambio(clientes?.Anterior ?? 0, clientes?.Periodo ?? 0)
            };
        }

        private async Task<double> CalcularTiempoPromedioPreparacionAsync(VentanaReportes ventana, CancellationToken ct)
        {
            // La base filtra lo inútil (solo pedidos con ambas fechas); el
            // promedio es en memoria porque la aritmética de TIME por servidor
            // (DateDiff de SQL Server) no existe en el proveedor SQLite de los tests.
            var query = _context.Pedidos
                .AsNoTracking()
                .Where(p => p.FechaEnPreparacion.HasValue && p.FechaEnvio.HasValue);

            if (ventana.Filtrado)
            {
                var desde = ventana.Desde;
                var hasta = ventana.Hasta;
                query = query.Where(p => p.FechaPedido >= desde && p.FechaPedido <= hasta);
            }

            var conAmbasFechas = await query
                .Select(p => new { p.FechaEnPreparacion, p.FechaEnvio })
                .ToListAsync(ct);

            var horas = conAmbasFechas
                .Select(p => (p.FechaEnvio!.Value - p.FechaEnPreparacion!.Value).TotalHours)
                .Where(h => h >= 0)
                .ToList();

            return horas.Any() ? horas.Average() : 0;
        }

        private async Task<List<VentasPorDiaHoraDto>> ObtenerVentasPorDiaHoraAsync(VentanaReportes ventana, CancellationToken ct)
        {
            // Ventana de 12 meses en Todo: el mapa de calor describe la operación
            // actual, no la historia completa (es tráfico de pedidos, no plata:
            // por eso vale el filtro de cancelados además del rango). Con un
            // período elegido manda la ventana del período.
            var query = _context.Pedidos
                .AsNoTracking()
                .Where(p => p.Estado != EstadoPedido.Cancelado);

            if (ventana.Filtrado)
            {
                var desde = ventana.Desde;
                var hasta = ventana.Hasta;
                query = query.Where(p => p.FechaPedido >= desde && p.FechaPedido <= hasta);
            }
            else
            {
                var haceDoceMeses = ventana.Ahora.AddMonths(-12);
                query = query.Where(p => p.FechaPedido >= haceDoceMeses);
            }

            var pedidos = await query
                .Select(p => new { p.FechaPedido })
                .ToListAsync(ct);

            var diasSemana = new Dictionary<DayOfWeek, string>
            {
                { DayOfWeek.Monday, "Lunes" },
                { DayOfWeek.Tuesday, "Martes" },
                { DayOfWeek.Wednesday, "Miércoles" },
                { DayOfWeek.Thursday, "Jueves" },
                { DayOfWeek.Friday, "Viernes" },
                { DayOfWeek.Saturday, "Sábado" },
                { DayOfWeek.Sunday, "Domingo" }
            };

            var diasOrden = new List<DayOfWeek>
            {
                DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
            };

            var datos = new Dictionary<DayOfWeek, Dictionary<string, int>>();
            foreach (var dia in diasOrden)
            {
                datos[dia] = new Dictionary<string, int>
                {
                    { "Madrugada", 0 },
                    { "Manana", 0 },
                    { "Tarde", 0 },
                    { "Noche", 0 }
                };
            }

            foreach (var pedido in pedidos)
            {
                var diaSemana = pedido.FechaPedido.DayOfWeek;
                var hora = pedido.FechaPedido.Hour;

                string franja = hora switch
                {
                    >= 0 and < 6 => "Madrugada",
                    >= 6 and < 12 => "Manana",
                    >= 12 and < 18 => "Tarde",
                    _ => "Noche"
                };

                if (datos.ContainsKey(diaSemana))
                {
                    datos[diaSemana][franja]++;
                }
            }

            return diasOrden.Select((dia, index) => new VentasPorDiaHoraDto
            {
                DiaSemana = diasSemana[dia],
                OrdenDia = index,
                Madrugada = datos[dia]["Madrugada"],
                Manana = datos[dia]["Manana"],
                Tarde = datos[dia]["Tarde"],
                Noche = datos[dia]["Noche"]
            }).ToList();
        }

        private async Task<List<StockInmovilizadoDto>> ObtenerStockInmovilizadoAsync(CancellationToken ct)
        {
            // Stock inmovilizado es una foto actual (ventana propia de 90 días),
            // no depende del período elegido en el dashboard.
            var fechaLimite = DateTime.Now.AddDays(-90);

            // Producto + categoría se proyectan juntos: no hace falta materializar
            // la entidad completa para mostrar la tabla.
            var productosConStock = await _context.Productos
                .AsNoTracking()
                .Where(p => p.Stock > 0 && p.Activo)
                .Select(p => new
                {
                    p.ProductoId,
                    p.Nombre,
                    Categoria = p.Categoria!.Nombre,
                    p.Stock,
                    p.Precio,
                    p.ImagenUrl
                })
                .ToListAsync(ct);

            // Una sola pasada por las ventas aprobadas: la última fecha y si hubo
            // movimiento en la ventana de 90 días salen de la misma agrupación.
            var ventasPorProducto = await _context.DetallesPedido
                .AsNoTracking()
                .Where(dp => dp.Pedido.EstadoPago == EstadoPago.Aprobado)
                .GroupBy(dp => dp.ProductoId)
                .Select(g => new
                {
                    ProductoId = g.Key,
                    UltimaVenta = g.Max(dp => dp.Pedido.FechaPedido),
                    VendidoRecientemente = g.Any(dp => dp.Pedido.FechaPedido >= fechaLimite)
                })
                .ToListAsync(ct);

            var ventasMap = ventasPorProducto.ToDictionary(v => v.ProductoId);

            var stockInmovilizado = productosConStock
                .Where(p => !ventasMap.TryGetValue(p.ProductoId, out var venta) || !venta.VendidoRecientemente)
                .Select(p =>
                {
                    ventasMap.TryGetValue(p.ProductoId, out var venta);
                    var ultimaVenta = venta?.UltimaVenta;
                    // Sin ventas = null: la vista muestra el badge "Nunca", no
                    // un mentiroso "90 días" heredado del viejo default.
                    var diasSinVenta = ultimaVenta.HasValue
                        ? (int)(DateTime.Now - ultimaVenta.Value).Days
                        : (int?)null;

                    return new StockInmovilizadoDto
                    {
                        ProductoId = p.ProductoId,
                        Nombre = p.Nombre,
                        Categoria = p.Categoria,
                        Stock = p.Stock,
                        Precio = p.Precio,
                        ValorInvertido = p.Stock * p.Precio,
                        ImagenUrl = p.ImagenUrl,
                        UltimaVenta = ultimaVenta,
                        DiasSinVenta = diasSinVenta
                    };
                })
                .OrderByDescending(s => s.ValorInvertido)
                .ToList();

            return stockInmovilizado;
        }

        private async Task<List<ProductoMasVendidoDto>> ObtenerTopProductosAsync(int cantidad, VentanaReportes ventana, CancellationToken ct)
        {
            return await DetallesAprobadosEnVentana(ventana)
                .GroupBy(dp => new { dp.ProductoId, dp.Producto.Nombre, dp.Producto.ImagenUrl, Categoria = dp.Producto.Categoria!.Nombre })
                .Select(g => new ProductoMasVendidoDto
                {
                    ProductoId = g.Key.ProductoId,
                    Nombre = g.Key.Nombre,
                    Categoria = g.Key.Categoria,
                    ImagenUrl = g.Key.ImagenUrl,
                    CantidadVendida = g.Sum(dp => dp.Cantidad),
                    TotalVentas = g.Sum(dp => dp.Cantidad * dp.PrecioUnitario)
                })
                .OrderByDescending(p => p.CantidadVendida)
                .Take(cantidad)
                .ToListAsync(ct);
        }

        private async Task<List<ClienteTopDto>> ObtenerTopClientesAsync(int cantidad, VentanaReportes ventana, CancellationToken ct)
        {
            var clientes = await PedidosAprobadosEnVentana(ventana)
                .Where(p => p.Usuario.Rol == Rol.Usuario)
                .GroupBy(p => new { p.UsuarioId, p.Usuario.Nombre, p.Usuario.Apellido, p.Usuario.Email })
                .Select(g => new
                {
                    g.Key.UsuarioId,
                    NombreCompleto = g.Key.Nombre + " " + g.Key.Apellido,
                    g.Key.Email,
                    TotalPedidos = g.Count(),
                    TotalGastado = g.SelectMany(p => p.DetallesPedido).Sum(dp => dp.Cantidad * dp.PrecioUnitario) + g.Sum(p => p.CostoEnvio),
                    UltimaCompra = g.Max(p => p.FechaPedido)
                })
                .OrderByDescending(c => c.TotalGastado)
                .Take(cantidad)
                .ToListAsync(ct);

            return clientes.Select(c => new ClienteTopDto
            {
                UsuarioId = c.UsuarioId,
                NombreCompleto = c.NombreCompleto,
                Email = c.Email,
                TotalPedidos = c.TotalPedidos,
                TotalGastado = c.TotalGastado,
                UltimaCompra = c.UltimaCompra
            }).ToList();
        }

        private async Task<List<VentaPorCategoriaDto>> ObtenerVentasPorCategoriaAsync(VentanaReportes ventana, CancellationToken ct)
        {
            var ventas = await DetallesAprobadosEnVentana(ventana)
                .GroupBy(dp => dp.Producto.Categoria!.Nombre)
                .Select(g => new VentaPorCategoriaDto
                {
                    Categoria = g.Key,
                    CantidadProductos = g.Sum(dp => dp.Cantidad),
                    TotalVentas = g.Sum(dp => dp.Cantidad * dp.PrecioUnitario)
                })
                .OrderByDescending(v => v.TotalVentas)
                .ToListAsync(ct);

            var totalVentas = ventas.Sum(v => v.TotalVentas);
            foreach (var venta in ventas)
            {
                venta.PorcentajeDelTotal = totalVentas > 0 ? (int)(venta.TotalVentas / totalVentas * 100) : 0;
            }

            return ventas;
        }

        private async Task<List<VentaPorMesDto>> ObtenerVentasPorMesAsync(VentanaReportes ventana, CancellationToken ct)
        {
            // La evolución adapta la granularidad: diaria hasta Último mes (un
            // punto por día, label dd/MM) y mensual de 3 meses en adelante (3 y 6
            // meses arrancan en el mes de Desde; 12m y Todo muestran los 12 meses
            // calendario desde el día 1 del mes -11). Los períodos sin ventas se
            // rellenan con 0.
            if (ventana.Periodo is PeriodoReportes.UltimoDia
                or PeriodoReportes.Ultimos3Dias
                or PeriodoReportes.UltimaSemana
                or PeriodoReportes.UltimoMes)
            {
                return await ObtenerVentasPorDiaAsync(ventana, ct);
            }

            var inicioMes = ventana.Periodo is PeriodoReportes.Ultimos3Meses or PeriodoReportes.Ultimos6Meses
                ? new DateTime(ventana.Desde.Year, ventana.Desde.Month, 1)
                : new DateTime(ventana.Ahora.Year, ventana.Ahora.Month, 1).AddMonths(-11);
            var finExclusivo = new DateTime(ventana.Ahora.Year, ventana.Ahora.Month, 1).AddMonths(1);

            var inicioDatos = ventana.Filtrado ? ventana.Desde : inicioMes;
            var finDatos = ventana.Filtrado ? ventana.Hasta.AddTicks(1) : finExclusivo;

            var ventasPorMes = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.FechaPedido >= inicioDatos && p.FechaPedido < finDatos && p.EstadoPago == EstadoPago.Aprobado)
                .GroupBy(p => new { p.FechaPedido.Year, p.FechaPedido.Month })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    TotalVentas = g.SelectMany(p => p.DetallesPedido).Sum(dp => dp.Cantidad * dp.PrecioUnitario) + g.Sum(p => p.CostoEnvio),
                    CantidadPedidos = g.Count()
                })
                .ToListAsync(ct);

            var porMes = ventasPorMes.ToDictionary(v => (v.Year, v.Month));
            var serie = new List<VentaPorMesDto>();
            for (var mes = inicioMes; mes < finExclusivo; mes = mes.AddMonths(1))
            {
                porMes.TryGetValue((mes.Year, mes.Month), out var venta);
                serie.Add(new VentaPorMesDto
                {
                    Mes = mes.Month,
                    Anio = mes.Year,
                    NombreMes = ObtenerNombreMes(mes.Month, mes.Year),
                    TotalVentas = venta?.TotalVentas ?? 0m,
                    CantidadPedidos = venta?.CantidadPedidos ?? 0
                });
            }

            return serie;
        }

        private async Task<List<VentaPorMesDto>> ObtenerVentasPorDiaAsync(VentanaReportes ventana, CancellationToken ct)
        {
            var inicio = ventana.Desde.Date;
            var fin = ventana.Ahora.Date;
            var finDatos = ventana.Hasta.AddTicks(1);

            var ventasPorDia = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.FechaPedido >= inicio && p.FechaPedido < finDatos && p.EstadoPago == EstadoPago.Aprobado)
                .GroupBy(p => new { p.FechaPedido.Year, p.FechaPedido.Month, p.FechaPedido.Day })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    g.Key.Day,
                    TotalVentas = g.SelectMany(p => p.DetallesPedido).Sum(dp => dp.Cantidad * dp.PrecioUnitario) + g.Sum(p => p.CostoEnvio),
                    CantidadPedidos = g.Count()
                })
                .ToListAsync(ct);

            var porDia = ventasPorDia.ToDictionary(v => new DateTime(v.Year, v.Month, v.Day));
            var serie = new List<VentaPorMesDto>();
            for (var dia = inicio; dia <= fin; dia = dia.AddDays(1))
            {
                porDia.TryGetValue(dia, out var venta);
                serie.Add(new VentaPorMesDto
                {
                    Mes = dia.Month,
                    Anio = dia.Year,
                    NombreMes = dia.ToString("dd/MM", CultureInfo.InvariantCulture),
                    TotalVentas = venta?.TotalVentas ?? 0m,
                    CantidadPedidos = venta?.CantidadPedidos ?? 0
                });
            }

            return serie;
        }

        private async Task<EstadisticasPedidosDto> ObtenerEstadisticasPedidosAsync(VentanaReportes ventana, CancellationToken ct)
        {
            var estados = await PedidosEnVentana(ventana)
                .GroupBy(p => p.Estado)
                .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
                .ToListAsync(ct);

            var totalPedidos = estados.Sum(e => e.Cantidad);

            int nuevos = estados.FirstOrDefault(e => e.Estado == EstadoPedido.Nuevo)?.Cantidad ?? 0;
            int enPreparacion = estados.FirstOrDefault(e => e.Estado == EstadoPedido.EnPreparacion)?.Cantidad ?? 0;
            int enviados = estados.FirstOrDefault(e => e.Estado == EstadoPedido.Enviado)?.Cantidad ?? 0;
            int entregados = estados.FirstOrDefault(e => e.Estado == EstadoPedido.Entregado)?.Cantidad ?? 0;
            int cancelados = estados.FirstOrDefault(e => e.Estado == EstadoPedido.Cancelado)?.Cantidad ?? 0;

            return new EstadisticasPedidosDto
            {
                TotalNuevos = nuevos,
                TotalEnPreparacion = enPreparacion,
                TotalEnviados = enviados,
                TotalEntregados = entregados,
                TotalCancelados = cancelados,
                PorcentajeNuevos = totalPedidos > 0 ? (decimal)nuevos / totalPedidos * 100 : 0,
                PorcentajeEnPreparacion = totalPedidos > 0 ? (decimal)enPreparacion / totalPedidos * 100 : 0,
                PorcentajeEnviados = totalPedidos > 0 ? (decimal)enviados / totalPedidos * 100 : 0,
                PorcentajeEntregados = totalPedidos > 0 ? (decimal)entregados / totalPedidos * 100 : 0,
                PorcentajeCancelados = totalPedidos > 0 ? (decimal)cancelados / totalPedidos * 100 : 0
            };
        }

        private async Task<List<VentaPorMetodoDePagoDto>> ObtenerVentasPorMetodoDePagoAsync(VentanaReportes ventana, CancellationToken ct)
        {
            // Fetch del enum (la columna es texto) y agrupación en memoria: los
            // GroupBy sobre columnas con converter son frágiles de traducir y el
            // volumen lo permite (el dashboard cachea 60 s).
            var filas = await PedidosAprobadosEnVentana(ventana)
                .Select(p => new
                {
                    p.MetodoPago,
                    Total = p.DetallesPedido.Sum(dp => dp.Cantidad * dp.PrecioUnitario) + p.CostoEnvio
                })
                .ToListAsync(ct);

            var ventas = filas
                .GroupBy(f => MetodoPagoLegible.Nombre(f.MetodoPago))
                .Select(g => new VentaPorMetodoDePagoDto
                {
                    MetodoDePago = g.Key,
                    CantidadPedidos = g.Count(),
                    TotalVentas = g.Sum(f => f.Total)
                })
                .OrderByDescending(v => v.TotalVentas)
                .ToList();

            var totalVentas = ventas.Sum(v => v.TotalVentas);
            foreach (var venta in ventas)
            {
                venta.PorcentajeDelTotal = totalVentas > 0 ? (int)(venta.TotalVentas / totalVentas * 100) : 0;
            }

            return ventas;
        }

        private decimal CalcularPorcentajeCambio(decimal valorAnterior, decimal valorActual)
        {
            if (valorAnterior == 0) return valorActual > 0 ? 100 : 0;
            return (valorActual - valorAnterior) / valorAnterior * 100;
        }

        private string ObtenerNombreMes(int mes, int anio)
        {
            var cultura = new CultureInfo("es-AR");
            return cultura.DateTimeFormat.GetMonthName(mes) + " " + anio;
        }
    }
}
