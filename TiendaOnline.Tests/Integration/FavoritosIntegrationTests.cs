using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Corazón de favoritos contra la app real: el POST responde JSON con el
    /// estado resultante y el total del usuario (el badge no cuenta solo), cada
    /// usuario ve únicamente lo suyo y el endpoint exige sesión y antiforgery.
    /// </summary>
    [Collection("Integracion")]
    public class FavoritosIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public FavoritosIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
            => Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

        private static async Task<string> ObtenerToken(HttpClient client)
        {
            var catalogo = await client.GetAsync("/Productos");
            Assert.Equal(HttpStatusCode.OK, catalogo.StatusCode);
            return ExtraerTokenAntiforgery(await catalogo.Content.ReadAsStringAsync());
        }

        private static async Task<(HttpResponseMessage respuesta, JsonElement datos)> Alternar(
            HttpClient client, string token, int productoId)
        {
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["productoId"] = productoId.ToString()
            };
            var respuesta = await client.PostAsync("/Favoritos/Alternar", new FormUrlEncodedContent(form));
            var datos = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync()).RootElement;
            return (respuesta, datos);
        }

        [Fact]
        public async Task Alternar_ConAntiforgery_DevuelveEstadoCantidadYPersiste()
        {
            _app.ResetMocks();
            var (usuarioId, productoId) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Fav-" + Guid.NewGuid().ToString("N")[..8]);
                return (usuario.UsuarioId, producto.ProductoId);
            });
            var client = _app.CreateClientAs(usuarioId);
            var token = await ObtenerToken(client);

            var (alta, datosAlta) = await Alternar(client, token, productoId);

            Assert.Equal(HttpStatusCode.OK, alta.StatusCode);
            Assert.True(datosAlta.GetProperty("esFavorito").GetBoolean());
            Assert.Equal(1, datosAlta.GetProperty("cantidad").GetInt32());
            Assert.True(_app.WithDb(ctx => ctx.FavoritosUsuarios.Any(
                f => f.UsuarioId == usuarioId && f.ProductoId == productoId)));

            var (baja, datosBaja) = await Alternar(client, token, productoId);

            Assert.Equal(HttpStatusCode.OK, baja.StatusCode);
            Assert.False(datosBaja.GetProperty("esFavorito").GetBoolean());
            Assert.Equal(0, datosBaja.GetProperty("cantidad").GetInt32());
            Assert.False(_app.WithDb(ctx => ctx.FavoritosUsuarios.Any(
                f => f.UsuarioId == usuarioId && f.ProductoId == productoId)));
        }

        [Fact]
        public async Task Alternar_ProductoInactivo_BadRequestConMensajeCurado()
        {
            _app.ResetMocks();
            var (usuarioId, productoId) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx);
                producto.Activo = false;
                ctx.SaveChanges();
                return (usuario.UsuarioId, producto.ProductoId);
            });
            var client = _app.CreateClientAs(usuarioId);
            var token = await ObtenerToken(client);

            var (respuesta, datos) = await Alternar(client, token, productoId);

            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
            Assert.Equal("El producto ya no está disponible.", datos.GetProperty("mensaje").GetString());
            Assert.False(_app.WithDb(ctx => ctx.FavoritosUsuarios.Any(f => f.UsuarioId == usuarioId)));
        }

        [Fact]
        public async Task Alternar_SinTokenAntiforgery_BadRequest()
        {
            _app.ResetMocks();
            var (usuarioId, productoId) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx);
                return (usuario.UsuarioId, producto.ProductoId);
            });
            var client = _app.CreateClientAs(usuarioId);

            var respuesta = await client.PostAsync("/Favoritos/Alternar",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["productoId"] = productoId.ToString()
                }));

            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        }

        [Fact]
        public async Task Alternar_Anonimo_RechazadoSinSesion()
        {
            _app.ResetMocks();
            var productoId = _app.WithDb(ctx => TestDatabase.SeedProducto(ctx).ProductoId);
            var client = _app.CreateAnonymousClient();

            var respuesta = await client.PostAsync("/Favoritos/Alternar",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["productoId"] = productoId.ToString()
                }));

            // El host de test resuelve el challenge con 401; en producción el
            // cookie auth redirige al login. Lo que fija el test es el rechazo.
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        }

        [Fact]
        public async Task Index_CadaUsuarioVeSoloSusFavoritos()
        {
            _app.ResetMocks();
            var (usuarioId, productoPropio, productoAjeno) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var otro = TestDatabase.SeedUsuario(ctx);
                var propio = TestDatabase.SeedProducto(ctx, nombre: "Mio-" + Guid.NewGuid().ToString("N")[..8]);
                var ajeno = TestDatabase.SeedProducto(ctx, nombre: "Ajeno-" + Guid.NewGuid().ToString("N")[..8]);
                ctx.FavoritosUsuarios.Add(new TiendaOnline.Domain.Entities.FavoritoUsuario
                {
                    UsuarioId = usuario.UsuarioId,
                    ProductoId = propio.ProductoId
                });
                ctx.FavoritosUsuarios.Add(new TiendaOnline.Domain.Entities.FavoritoUsuario
                {
                    UsuarioId = otro.UsuarioId,
                    ProductoId = ajeno.ProductoId
                });
                ctx.SaveChanges();
                return (usuario.UsuarioId, propio.Nombre, ajeno.Nombre);
            });
            var client = _app.CreateClientAs(usuarioId);

            var respuesta = await client.GetAsync("/Favoritos");
            var html = await respuesta.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            Assert.Contains(productoPropio, html);
            Assert.DoesNotContain(productoAjeno, html);
        }

        [Fact]
        public async Task Index_SinFavoritos_MuestraEstadoVacio()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx).UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var respuesta = await client.GetAsync("/Favoritos");
            var html = await respuesta.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            Assert.Contains("Todavía no guardaste favoritos", html);
        }
    }
}
