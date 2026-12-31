using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using TiendaOnline.Application.Reportes;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Reportes;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Reportes
{
    /// <summary>
    /// El dashboard de reportes armado contra datos ya vividos: las métricas se
    /// calculan en memoria con entidades de contexto fresco, así que un Include
    /// faltante en el fetch no lo tapa nada (en producción cada request arranca
    /// sin nada tracked).
    /// </summary>
    public class ReportesTests
    {
        private readonly TestDatabase _db = new();

        [Fact]
        public async Task ObtenerStockInmovilizadoAsync_ContextoFresco_NombraLaCategoria()
        {
            // Seed en un contexto y lectura en OTRO: si el fetch del armado no
            // Include a la categoría, p.Categoria queda NULL y p.Categoria.Nombre
            // tira NullReferenceException.
            using (var seed = _db.CreateContext())
            {
                TestDatabase.SeedProducto(seed, stock: 5);
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync();

            var stock = Assert.Single(datos.StockInmovilizado);
            Assert.Equal(5, stock.Stock);
            Assert.False(string.IsNullOrWhiteSpace(stock.Categoria));
            Assert.Equal("Categoria Test", stock.Categoria);
        }

        [Fact]
        public async Task ObtenerDatosAsync_SoloLosPagosAprobados_CuentanComoVenta()
        {
            // Regla del dinero: "venta" = EstadoPago Aprobado. Un pendiente
            // (transferencia no pagada) y un rechazado no suman a los totales.
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 100, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-5)); // venta real: $100

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 3,
                    estado: EstadoPedido.Nuevo, estadoPago: EstadoPago.Pendiente,
                    fechaPedido: DateTime.Now.AddHours(-5)); // pendiente: no vende

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 2,
                    estado: EstadoPedido.Cancelado, estadoPago: EstadoPago.Rechazado,
                    fechaPedido: DateTime.Now.AddDays(-2)); // rechazado: no vende
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync();

            Assert.Equal(100m, datos.MetricasGenerales.VentasTotales);

            var venta = Assert.Single(datos.VentasPorMetodoDePago);
            Assert.Equal(1, venta.CantidadPedidos);
            Assert.Equal(100m, venta.TotalVentas);
        }

        [Fact]
        public async Task ObtenerDatosAsync_LaVentaEsSubtotalMasEnvio_YElTicketPromedioDividePorCobrados()
        {
            // La venta es la plata REAL cobrada (MP cobra subtotal + envío) y el
            // ticket promedio reparte entre pedidos QUE PAGARON - el pendiente con
            // su envío imaginario no infla nada.
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 100, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-3), costoEnvio: 50); // venta: 100 + 50

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 3,
                    estado: EstadoPedido.Nuevo, estadoPago: EstadoPago.Pendiente,
                    fechaPedido: DateTime.Now.AddHours(-5), costoEnvio: 999); // pendiente: no existe para la venta
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync();

            Assert.Equal(150m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(150m, datos.MetricasGenerales.PromedioVentaPorPedido);

            var venta = Assert.Single(datos.VentasPorMetodoDePago);
            Assert.Equal(150m, venta.TotalVentas);
        }

        [Fact]
        public async Task ObtenerDatosAsync_ElMapaCalendario_MiraSoloElUltimoAnio()
        {
            // El mapa día/franja describe la operación actual: un pedido del año
            // pasado (cobrado) no entra.
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 100, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddMonths(-13)); // fuera de la ventana

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-1)); // adentro
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync();

            var pedidosEnElMapa = datos.VentasPorDiaHora.Sum(v => v.Madrugada + v.Manana + v.Tarde + v.Noche);
            Assert.Equal(1, pedidosEnElMapa);
        }

        [Fact]
        public async Task ObtenerDatosAsync_ProductoNuncaVendido_NoFingeNoventaDias()
        {
            // DiasSinVenta es null cuando no hay ventas: la vista muestra "Nunca",
            // no el default mentiroso de 90 que el front leía como "hace 90 días".
            using (var seed = _db.CreateContext())
            {
                TestDatabase.SeedProducto(seed, stock: 3);
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync();

            var stock = Assert.Single(datos.StockInmovilizado);
            Assert.Null(stock.DiasSinVenta);
            Assert.Null(stock.UltimaVenta);
        }

        [Fact]
        public async Task ObtenerDatosAsync_MismoCache_DevuelveElMismoDatos_CacheNuevo_RecorreOtraVez()
        {
            // El dashboard se guarda 60s: con el mismo cache, una segunda llamada
            // (aunque la base cambie debajo) devuelve el MISMO objeto armado; con
            // un cache nuevo, el armado re-corre consultas y ve los cambios.
            var cache = new MemoryCache(new MemoryCacheOptions());

            using var context = _db.CreateContext();
            var datosPrimero = await new ReportesService(context, cache).ObtenerDatosAsync();

            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 100, stock: 50);
                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado);
            }

            var datosSegundo = await new ReportesService(_db.CreateContext(), cache).ObtenerDatosAsync();
            Assert.Same(datosPrimero, datosSegundo); // cache vigente: ni miró el cambio

            var datosFrescos = await new ReportesService(_db.CreateContext(), new MemoryCache(new MemoryCacheOptions())).ObtenerDatosAsync();
            Assert.NotSame(datosPrimero, datosFrescos); // cache nuevo: re-corrió consultas
            Assert.True(datosFrescos.MetricasGenerales.VentasTotales >= datosPrimero.MetricasGenerales.VentasTotales);
        }

        [Fact]
        public async Task ObtenerDatosAsync_UltimaSemana_FiltraYComparaConLaVentanaAnterior()
        {
            // Preset Última semana: solo la venta de los últimos 7 días entra a
            // los totales, tablas y mapa; la ventana anterior de igual duración
            // alimenta el % de variación y la venta vieja queda fuera de todo.
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var productoPeriodo = TestDatabase.SeedProducto(seed, precio: 100, stock: 50, nombre: "Prod Periodo");
                var productoAnterior = TestDatabase.SeedProducto(seed, precio: 50, stock: 50, nombre: "Prod Anterior");
                var productoViejo = TestDatabase.SeedProducto(seed, precio: 200, stock: 50, nombre: "Prod Viejo");

                TestDatabase.SeedPedido(seed, cliente, productoPeriodo, cantidad: 1,
                    estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-2)); // $100 en ventana

                TestDatabase.SeedPedido(seed, cliente, productoAnterior, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.Date.AddDays(-10).AddHours(12)); // $50 en la ventana anterior

                TestDatabase.SeedPedido(seed, cliente, productoViejo, cantidad: 5,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-30)); // $1000 viejo: fuera
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.UltimaSemana);

            Assert.Equal(PeriodoReportes.UltimaSemana, datos.Periodo);
            Assert.Equal(100m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(100m, datos.MetricasGenerales.VentasMesActual);
            Assert.Equal(1, datos.MetricasGenerales.TotalPedidos);
            Assert.Equal(1, datos.MetricasGenerales.PedidosMesActual);
            Assert.Equal(100m, datos.MetricasGenerales.PromedioVentaPorPedido);
            Assert.Equal(100m, datos.MetricasGenerales.PorcentajeCambioVentas); // 100 vs 50
            Assert.Equal(0m, datos.MetricasGenerales.PorcentajeCambioPedidos); // 1 vs 1

            var topProducto = Assert.Single(datos.TopProductos);
            Assert.Equal("Prod Periodo", topProducto.Nombre);

            var topCliente = Assert.Single(datos.TopClientes);
            Assert.Equal(100m, topCliente.TotalGastado);
            Assert.Equal(1, topCliente.TotalPedidos);

            Assert.Equal(1, datos.EstadisticasPedidos.TotalEnviados);
            Assert.Equal(0, datos.EstadisticasPedidos.TotalEntregados);

            Assert.Equal(1, datos.VentasPorDiaHora.Sum(v => v.Madrugada + v.Manana + v.Tarde + v.Noche));

            // Serie diaria: 7 puntos, label dd/MM, último = hoy y ceros donde no hubo venta.
            Assert.Equal(7, datos.VentasPorMes.Count);
            Assert.Equal(DateTime.Now.Date.ToString("dd/MM", CultureInfo.InvariantCulture), datos.VentasPorMes[^1].NombreMes);
            Assert.Equal(100m, datos.VentasPorMes.Sum(v => v.TotalVentas));
            Assert.Contains(datos.VentasPorMes, v => v.TotalVentas == 0m);
        }

        [Fact]
        public async Task ObtenerDatosAsync_UltimoMes_SerieDiariaDe30PuntosYVentaDe10DiasEntra()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 30, stock: 50);
                var productoViejo = TestDatabase.SeedProducto(seed, precio: 70, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-10)); // $30 en ventana

                TestDatabase.SeedPedido(seed, cliente, productoViejo, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-40)); // $70: ventana anterior
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.UltimoMes);

            Assert.Equal(30m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(30, datos.VentasPorMes.Count);
            Assert.Equal(DateTime.Now.Date.AddDays(-29).ToString("dd/MM", CultureInfo.InvariantCulture), datos.VentasPorMes[0].NombreMes);
            Assert.Equal(DateTime.Now.Date.ToString("dd/MM", CultureInfo.InvariantCulture), datos.VentasPorMes[^1].NombreMes);
            Assert.Equal(30m, datos.VentasPorMes.Sum(v => v.TotalVentas));
            Assert.Equal(1, datos.VentasPorMes.Sum(v => v.CantidadPedidos));

            // La venta de 40 días no entra al mapa ni al top del período.
            Assert.Equal(1, datos.VentasPorDiaHora.Sum(v => v.Madrugada + v.Manana + v.Tarde + v.Noche));
            Assert.Equal(1, Assert.Single(datos.TopProductos).CantidadVendida);
        }

        [Fact]
        public async Task ObtenerDatosAsync_Ultimos3Meses_SerieMensualDesdeElMesDeLaVentana()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 40, stock: 50);
                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-5));
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.Ultimos3Meses);

            Assert.Equal(40m, datos.MetricasGenerales.VentasTotales);

            var cultura = CultureInfo.GetCultureInfo("es-AR");
            var primerMes = DateTime.Now.Date.AddDays(-89);
            var esperadoPrimero = cultura.DateTimeFormat.GetMonthName(primerMes.Month) + " " + primerMes.Year;
            var esperadoUltimo = cultura.DateTimeFormat.GetMonthName(DateTime.Now.Month) + " " + DateTime.Now.Year;

            // 3 o 4 meses calendario según en qué día del mes caiga hoy.
            Assert.InRange(datos.VentasPorMes.Count, 3, 4);
            Assert.Equal(esperadoPrimero, datos.VentasPorMes[0].NombreMes);
            Assert.Equal(esperadoUltimo, datos.VentasPorMes[^1].NombreMes);
            Assert.Equal(40m, datos.VentasPorMes.Sum(v => v.TotalVentas));
            Assert.Equal(1, datos.VentasPorMes.Sum(v => v.CantidadPedidos));
        }

        [Fact]
        public async Task ObtenerDatosAsync_Ultimos12Meses_ExcluyeLaVentaDeHace13MesesYSerieDe12Meses()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 80, stock: 50);
                var productoViejo = TestDatabase.SeedProducto(seed, precio: 500, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-2)); // $80

                TestDatabase.SeedPedido(seed, cliente, productoViejo, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddMonths(-13)); // $500: fuera de 12m
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.Ultimos12Meses);

            Assert.Equal(80m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(12, datos.VentasPorMes.Count);
            Assert.Equal(80m, datos.VentasPorMes.Sum(v => v.TotalVentas));
            Assert.Equal(80m, Assert.Single(datos.TopClientes).TotalGastado);
            Assert.Equal(1, Assert.Single(datos.TopClientes).TotalPedidos);
        }

        [Fact]
        public async Task ObtenerDatosAsync_StockInmovilizadoYBajoStock_NoDependenDelPeriodo()
        {
            // Stock inmovilizado y productos bajo stock son foto actual: con un
            // período sin ventas siguen apareciendo igual que en Todo.
            using (var seed = _db.CreateContext())
            {
                TestDatabase.SeedProducto(seed, stock: 5); // bajo stock (<10)
                TestDatabase.SeedProducto(seed, stock: 20); // stock normal
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.UltimaSemana);

            Assert.Equal(2, datos.StockInmovilizado.Count);
            Assert.Equal(1, datos.MetricasGenerales.ProductosBajoStock);
        }

        [Fact]
        public async Task ObtenerDatosAsync_MismoCache_PeriodosDistintos_NoSePisan()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 100, stock: 50);
                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-2)); // $100: entra en 7d y Todo
                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 3,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-60)); // $300: solo en Todo
            }

            var cache = new MemoryCache(new MemoryCacheOptions());

            var todo = await new ReportesService(_db.CreateContext(), cache).ObtenerDatosAsync(PeriodoReportes.Todo);
            var semana = await new ReportesService(_db.CreateContext(), cache).ObtenerDatosAsync(PeriodoReportes.UltimaSemana);

            Assert.Equal(PeriodoReportes.Todo, todo.Periodo);
            Assert.Equal(PeriodoReportes.UltimaSemana, semana.Periodo);
            Assert.Equal(400m, todo.MetricasGenerales.VentasTotales);
            Assert.Equal(100m, semana.MetricasGenerales.VentasTotales);

            var semanaCacheada = await new ReportesService(_db.CreateContext(), cache).ObtenerDatosAsync(PeriodoReportes.UltimaSemana);
            Assert.Same(semana, semanaCacheada); // cada período tiene su propia entrada
        }

        [Fact]
        public async Task ObtenerDatosAsync_UltimoDia_TomaSoloHoyYLaSerieTieneUnPunto()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 60, stock: 50);
                var productoAyer = TestDatabase.SeedProducto(seed, precio: 90, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now); // hoy: $60

                TestDatabase.SeedPedido(seed, cliente, productoAyer, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-1)); // ayer: fuera de Último día
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.UltimoDia);

            Assert.Equal(60m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(1, datos.MetricasGenerales.TotalPedidos);
            var punto = Assert.Single(datos.VentasPorMes);
            Assert.Equal(DateTime.Now.Date.ToString("dd/MM", CultureInfo.InvariantCulture), punto.NombreMes);
            Assert.Equal(60m, punto.TotalVentas);
            Assert.Equal(1, datos.VentasPorDiaHora.Sum(v => v.Madrugada + v.Manana + v.Tarde + v.Noche));
        }

        [Fact]
        public async Task ObtenerDatosAsync_Ultimos3Dias_TomaLaVentanaDeTresDiasYLaSerieTieneTresPuntos()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 25, stock: 50);
                var productoViejo = TestDatabase.SeedProducto(seed, precio: 70, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now); // hoy: $25

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 2,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-2)); // hace 2 días: $50 en ventana

                TestDatabase.SeedPedido(seed, cliente, productoViejo, cantidad: 5,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-5)); // $350: fuera
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.Ultimos3Dias);

            Assert.Equal(75m, datos.MetricasGenerales.VentasTotales);
            Assert.Equal(3, datos.VentasPorMes.Count);
            Assert.Equal(DateTime.Now.Date.AddDays(-2).ToString("dd/MM", CultureInfo.InvariantCulture), datos.VentasPorMes[0].NombreMes);
            Assert.Equal(DateTime.Now.Date.ToString("dd/MM", CultureInfo.InvariantCulture), datos.VentasPorMes[^1].NombreMes);
            Assert.Equal(75m, datos.VentasPorMes.Sum(v => v.TotalVentas));
            Assert.Equal(2, datos.VentasPorMes.Sum(v => v.CantidadPedidos));
        }

        [Fact]
        public async Task ObtenerDatosAsync_Ultimos6Meses_TomaVentasDe100DiasYExcluyeLaDe200()
        {
            using (var seed = _db.CreateContext())
            {
                var cliente = TestDatabase.SeedUsuario(seed);
                var producto = TestDatabase.SeedProducto(seed, precio: 10, stock: 50);
                var productoViejo = TestDatabase.SeedProducto(seed, precio: 200, stock: 50);

                TestDatabase.SeedPedido(seed, cliente, producto, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-100)); // $10 en 180 días

                TestDatabase.SeedPedido(seed, cliente, productoViejo, cantidad: 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado,
                    fechaPedido: DateTime.Now.AddDays(-200)); // $200: fuera
            }

            using var context = _db.CreateContext();
            var datos = await new ReportesService(context).ObtenerDatosAsync(PeriodoReportes.Ultimos6Meses);

            Assert.Equal(10m, datos.MetricasGenerales.VentasTotales);
            Assert.InRange(datos.VentasPorMes.Count, 6, 7);

            var cultura = CultureInfo.GetCultureInfo("es-AR");
            var primerMes = DateTime.Now.Date.AddDays(-179);
            Assert.Equal(
                cultura.DateTimeFormat.GetMonthName(primerMes.Month) + " " + primerMes.Year,
                datos.VentasPorMes[0].NombreMes);
            Assert.Equal(
                cultura.DateTimeFormat.GetMonthName(DateTime.Now.Month) + " " + DateTime.Now.Year,
                datos.VentasPorMes[^1].NombreMes);
            Assert.Equal(10m, datos.VentasPorMes.Sum(v => v.TotalVentas));
        }

        [Theory]
        [InlineData(null, PeriodoReportes.Todo)]
        [InlineData("", PeriodoReportes.Todo)]
        [InlineData("desconocido", PeriodoReportes.Todo)]
        [InlineData("todo", PeriodoReportes.Todo)]
        [InlineData("1d", PeriodoReportes.UltimoDia)]
        [InlineData("3d", PeriodoReportes.Ultimos3Dias)]
        [InlineData("7d", PeriodoReportes.UltimaSemana)]
        [InlineData("30D", PeriodoReportes.UltimoMes)]
        [InlineData("90d", PeriodoReportes.Ultimos3Meses)]
        [InlineData("180d", PeriodoReportes.Ultimos6Meses)]
        [InlineData("12m", PeriodoReportes.Ultimos12Meses)]
        public void PeriodoReportes_Parsear_ClavesYFallback(string? valor, PeriodoReportes esperado)
        {
            Assert.Equal(esperado, PeriodoReportesExtensions.Parsear(valor));
        }

        [Fact]
        public void PeriodoReportes_ClavesYEtiquetas_CoincidenConElContrato()
        {
            Assert.Equal("1d", PeriodoReportes.UltimoDia.Clave());
            Assert.Equal("3d", PeriodoReportes.Ultimos3Dias.Clave());
            Assert.Equal("7d", PeriodoReportes.UltimaSemana.Clave());
            Assert.Equal("30d", PeriodoReportes.UltimoMes.Clave());
            Assert.Equal("90d", PeriodoReportes.Ultimos3Meses.Clave());
            Assert.Equal("180d", PeriodoReportes.Ultimos6Meses.Clave());
            Assert.Equal("12m", PeriodoReportes.Ultimos12Meses.Clave());
            Assert.Equal("todo", PeriodoReportes.Todo.Clave());

            Assert.Equal("Todo", PeriodoReportes.Todo.Etiqueta());
            Assert.Equal("Último día", PeriodoReportes.UltimoDia.Etiqueta());
            Assert.Equal("Últimos 3 días", PeriodoReportes.Ultimos3Dias.Etiqueta());
            Assert.Equal("Última semana", PeriodoReportes.UltimaSemana.Etiqueta());
            Assert.Equal("Último mes", PeriodoReportes.UltimoMes.Etiqueta());
            Assert.Equal("Últimos 3 meses", PeriodoReportes.Ultimos3Meses.Etiqueta());
            Assert.Equal("Últimos 6 meses", PeriodoReportes.Ultimos6Meses.Etiqueta());
            Assert.Equal("Últimos 12 meses", PeriodoReportes.Ultimos12Meses.Etiqueta());

            Assert.Equal("Ventas del mes", PeriodoReportes.Todo.EtiquetaVentas());
            Assert.Equal("Ventas del período", PeriodoReportes.UltimoMes.EtiquetaVentas());
            Assert.Equal("vs mes anterior", PeriodoReportes.Todo.LeyendaComparacion());
            Assert.Equal("vs período anterior", PeriodoReportes.UltimoMes.LeyendaComparacion());
        }
    }
}
