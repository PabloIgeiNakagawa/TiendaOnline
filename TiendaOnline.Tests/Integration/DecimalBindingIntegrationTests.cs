using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Binding de decimales contra la app real con la cultura global es-AR:
    /// los &lt;input type="number"&gt; mandan punto decimal (invariant) y el binder
    /// global lo lee sin multiplicar por 1000. Cubre alta/edición de producto,
    /// oferta, denominaciones de gift card, filtros GET y validación en vivo de
    /// tarjeta de regalo.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class DecimalBindingIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public DecimalBindingIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
        {
            var coincidencia = Regex.Match(
                html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

            Assert.True(coincidencia.Success, "El formulario no renderizó el token de antiforgery.");
            return coincidencia.Groups[1].Value;
        }

        [Fact]
        public async Task AdminProductos_EditarConPrecioDecimal_GuardaValorExactoYLoRenderizaInvariant()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var (productoId, hojaId, adminId) = _app.WithDb(ctx =>
            {
                var padre = TestDatabase.SeedCategoria(ctx, $"Padre decimal {sufijo}");
                var hoja = TestDatabase.SeedCategoria(ctx, $"Hoja decimal {sufijo}", padre.CategoriaId);
                var producto = TestDatabase.SeedProducto(ctx, precio: 100m,
                    nombre: $"Prod decimal {sufijo}", categoriaId: hoja.CategoriaId);
                var admin = TestDatabase.SeedUsuario(ctx, $"decimal-producto-admin-{sufijo}@test.local", Rol.Administrador);
                return (producto.ProductoId, hoja.CategoriaId, admin.UsuarioId);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var edicion = await client.GetAsync($"/admin/productos/EditarProducto/{productoId}");
            var token = ExtraerTokenAntiforgery(await edicion.Content.ReadAsStringAsync());

            var response = await client.PostAsync($"/admin/productos/EditarProducto/{productoId}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["ProductoId"] = productoId.ToString(),
                    ["Nombre"] = $"Prod decimal editado {sufijo}",
                    ["Descripcion"] = "Precio con decimales",
                    ["Precio"] = "1234.56",
                    ["CategoriaId"] = hojaId.ToString()
                }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var producto = _app.WithDb(ctx =>
                ctx.Productos.AsNoTracking().Single(p => p.ProductoId == productoId));
            Assert.Equal(1234.56m, producto.Precio);

            var editar = await client.GetAsync($"/admin/productos/EditarProducto/{productoId}");
            Assert.Equal(HttpStatusCode.OK, editar.StatusCode);
            var html = await editar.Content.ReadAsStringAsync();
            Assert.Contains("value=\"1234.56\"", html);
        }

        [Fact]
        public async Task AdminOfertas_CrearConPrecioDecimal_GuardaValorExacto()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var (productoId, adminId) = _app.WithDb(ctx =>
            {
                var producto = TestDatabase.SeedProducto(ctx, precio: 5000m, nombre: $"Prod oferta {sufijo}");
                var admin = TestDatabase.SeedUsuario(ctx, $"decimal-oferta-admin-{sufijo}@test.local", Rol.Administrador);
                return (producto.ProductoId, admin.UsuarioId);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/admin/ofertas/Crear")).Content.ReadAsStringAsync());
            var inicio = DateTime.Now.AddHours(-1).ToString("yyyy-MM-ddTHH:mm");
            var fin = DateTime.Now.AddDays(10).ToString("yyyy-MM-ddTHH:mm");

            var response = await client.PostAsync("/admin/ofertas/Crear",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["ProductoId"] = productoId.ToString(),
                    ["PrecioOferta"] = "1999.99",
                    ["FechaInicio"] = inicio,
                    ["FechaFin"] = fin
                }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var oferta = _app.WithDb(ctx =>
                ctx.OfertasProducto.AsNoTracking().Single(o => o.ProductoId == productoId));
            Assert.Equal(1999.99m, oferta.PrecioOferta);
        }

        [Fact]
        public async Task Catalog_Index_ConRangoDecimal_FiltraPorPrecioExacto()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var (nombreBarato, nombreCaro) = _app.WithDb(ctx =>
            {
                var categoria = TestDatabase.SeedCategoria(ctx, $"Cat precio {sufijo}");
                var barato = TestDatabase.SeedProducto(ctx, precio: 150.50m,
                    nombre: $"Barato {sufijo}", categoriaId: categoria.CategoriaId);
                var caro = TestDatabase.SeedProducto(ctx, precio: 15050m,
                    nombre: $"Caro {sufijo}", categoriaId: categoria.CategoriaId);
                return (barato.Nombre, caro.Nombre);
            });
            var client = _app.CreateAnonymousClient();

            var response = await client.GetAsync("/Productos?precioMin=100.50&precioMax=200.50");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains(nombreBarato, html);
            Assert.DoesNotContain(nombreCaro, html);
            // El input type=number muestra el valor con punto (invariant), no con coma.
            Assert.Contains("value=\"100.5\"", html);
        }

        [Fact]
        public async Task AdminPedidos_Listado_ConRangoDecimal_FiltraPorTotalExacto()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var ids = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, $"decimal-pedidos-admin-{sufijo}@test.local", Rol.Administrador);
                var cliente = TestDatabase.SeedUsuario(ctx, $"decimal-pedidos-cliente-{sufijo}@test.local");
                var prodBarato = TestDatabase.SeedProducto(ctx, precio: 150.50m);
                var prodCaro = TestDatabase.SeedProducto(ctx, precio: 15050m);
                var barato = TestDatabase.SeedPedido(ctx, cliente, prodBarato, 1);
                var caro = TestDatabase.SeedPedido(ctx, cliente, prodCaro, 1);
                return (AdminId: admin.UsuarioId, BaratoId: barato.PedidoId, CaroId: caro.PedidoId);
            });
            var client = _app.CreateClientAs(ids.AdminId, new[] { "Administrador" });

            var barato = await client.GetAsync(
                $"/admin/pedidos/Listado?busqueda={ids.BaratoId}&MontoMin=100.50&MontoMax=200.50");
            Assert.Equal(HttpStatusCode.OK, barato.StatusCode);
            Assert.Contains($"data-id=\"{ids.BaratoId}\"", await barato.Content.ReadAsStringAsync());

            var caro = await client.GetAsync(
                $"/admin/pedidos/Listado?busqueda={ids.CaroId}&MontoMin=100.50&MontoMax=200.50");
            Assert.Equal(HttpStatusCode.OK, caro.StatusCode);
            Assert.DoesNotContain($"data-id=\"{ids.CaroId}\"", await caro.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Checkout_ValidarTarjetaRegalo_TotalDecimal_DevuelveMontoAplicableExacto()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var (usuarioId, codigo) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx, $"decimal-validar-gift-{sufijo}@test.local");
                var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 30000m);
                return (usuario.UsuarioId, tarjeta.Codigo);
            });
            var client = _app.CreateClientAs(usuarioId);

            var response = await client.GetAsync(
                $"/Checkout/ValidarTarjetaRegalo?codigo={Uri.EscapeDataString(codigo)}&total=1234.56");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var raiz = json.RootElement;
            Assert.True(raiz.GetProperty("valida").GetBoolean());
            Assert.Equal(30000m, raiz.GetProperty("saldo").GetDecimal());
            Assert.Equal(1234.56m, raiz.GetProperty("montoAplicable").GetDecimal());
        }

        [Fact]
        public async Task AdminGiftCard_Montos_CrearYEditarConMontoDecimal_GuardaValorExacto()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, $"decimal-montos-admin-{sufijo}@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var token = ExtraerTokenAntiforgery(
                await (await client.GetAsync("/admin/tarjetas-regalo/Montos")).Content.ReadAsStringAsync());

            var crear = await client.PostAsync("/admin/tarjetas-regalo/CrearMonto",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["Monto"] = "7777.77",
                    ["Orden"] = "8"
                }));

            Assert.Equal(HttpStatusCode.Found, crear.StatusCode);
            var denominacion = _app.WithDb(ctx => ctx.MontosTarjetaRegalo.AsNoTracking()
                .Single(m => m.Monto == 7777.77m && m.Orden == 8));
            Assert.True(denominacion.Activo);

            var editar = await client.PostAsync("/admin/tarjetas-regalo/EditarMonto",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["MontoTarjetaRegaloId"] = denominacion.MontoTarjetaRegaloId.ToString(),
                    ["Monto"] = "8888.88",
                    ["Activo"] = "false",
                    ["Orden"] = "9"
                }));

            Assert.Equal(HttpStatusCode.Found, editar.StatusCode);
            var editada = _app.WithDb(ctx => ctx.MontosTarjetaRegalo.AsNoTracking()
                .Single(m => m.MontoTarjetaRegaloId == denominacion.MontoTarjetaRegaloId));
            Assert.Equal(8888.88m, editada.Monto);
            Assert.Equal(9, editada.Orden);
            Assert.False(editada.Activo);
        }
    }
}
