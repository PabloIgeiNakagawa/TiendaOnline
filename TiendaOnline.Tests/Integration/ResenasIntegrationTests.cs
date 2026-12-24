using System.Net;
using System.Text.RegularExpressions;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Reseñas de producto contra la app real: la ficha muestra el resumen y la
    /// lista, el POST exige sesión + antiforgery y solo publica quien tiene una
    /// compra entregada; volver a guardar edita la propia reseña.
    /// </summary>
    [Collection("Integracion")]
    public class ResenasIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public ResenasIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
            => Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

        private static async Task<string> ObtenerToken(HttpClient client, int productoId)
        {
            var ficha = await client.GetAsync($"/Productos/Detalles?id={productoId}");
            Assert.Equal(HttpStatusCode.OK, ficha.StatusCode);
            return ExtraerTokenAntiforgery(await ficha.Content.ReadAsStringAsync());
        }

        private static Task<HttpResponseMessage> Guardar(
            HttpClient client, string? token, int productoId, int puntuacion, string? comentario = null)
        {
            var form = new Dictionary<string, string>
            {
                ["productoId"] = productoId.ToString(),
                ["puntuacion"] = puntuacion.ToString()
            };
            if (token is not null)
                form["__RequestVerificationToken"] = token;
            if (comentario is not null)
                form["comentario"] = comentario;
            return client.PostAsync("/Resenas/Guardar", new FormUrlEncodedContent(form));
        }

        [Fact]
        public async Task Detalles_ConResenas_MuestraPromedioAutorYComentario()
        {
            _app.ResetMocks();
            var (productoId, nombreProducto) = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]);
                TestDatabase.SeedResena(ctx, usuario, producto, 4, "Muy buen producto");
                return (producto.ProductoId, producto.Nombre);
            });
            var client = _app.CreateAnonymousClient();

            var respuesta = await client.GetAsync($"/Productos/Detalles?id={productoId}");
            var html = WebUtility.HtmlDecode(await respuesta.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            Assert.Contains(nombreProducto, html);
            Assert.Contains("Reseñas de clientes", html);
            Assert.Contains("4,0", html);
            Assert.Contains("1 reseña", html);
            Assert.Contains("Test U.", html);
            Assert.Contains("Muy buen producto", html);
            Assert.Contains("Iniciá sesión", html);
            Assert.DoesNotContain("Publicar reseña", html);
        }

        [Fact]
        public async Task Guardar_CompraEntregada_PublicaYVuelveALaFicha()
        {
            _app.ResetMocks();
            var ids = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]);
                var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado);
                return (UsuarioId: usuario.UsuarioId, ProductoId: producto.ProductoId, PedidoId: pedido.PedidoId);
            });
            var client = _app.CreateClientAs(ids.UsuarioId);
            var token = await ObtenerToken(client, ids.ProductoId);

            var respuesta = await Guardar(client, token, ids.ProductoId, 5, "Excelente atención");

            Assert.Equal(HttpStatusCode.Found, respuesta.StatusCode);
            var destino = respuesta.Headers.Location?.ToString();
            Assert.Contains($"/Productos/Detalles?id={ids.ProductoId}", destino);
            Assert.Contains("#resenas", destino);

            var resena = _app.WithDb(ctx => ctx.ResenasProducto.Single(
                r => r.UsuarioId == ids.UsuarioId && r.ProductoId == ids.ProductoId));
            Assert.Equal(5, resena.Puntuacion);
            Assert.Equal("Excelente atención", resena.Comentario);
            Assert.Equal(ids.PedidoId, resena.PedidoId);

            var ficha = await client.GetAsync($"/Productos/Detalles?id={ids.ProductoId}");
            var html = WebUtility.HtmlDecode(await ficha.Content.ReadAsStringAsync());
            Assert.Contains("Tu reseña se publicó correctamente.", html);
            Assert.Contains("Excelente atención", html);
            Assert.Contains("Editá tu reseña", html);
        }

        [Fact]
        public async Task Guardar_SinCompraEntregada_AvisaYSinFila()
        {
            _app.ResetMocks();
            var ids = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]);
                return (UsuarioId: usuario.UsuarioId, ProductoId: producto.ProductoId);
            });
            var client = _app.CreateClientAs(ids.UsuarioId);
            var token = await ObtenerToken(client, ids.ProductoId);

            var respuesta = await Guardar(client, token, ids.ProductoId, 5, "No compré");

            Assert.Equal(HttpStatusCode.Found, respuesta.StatusCode);
            var ficha = await client.GetAsync($"/Productos/Detalles?id={ids.ProductoId}");
            var html = WebUtility.HtmlDecode(await ficha.Content.ReadAsStringAsync());
            Assert.Contains("Solo pueden reseñar quienes compraron y recibieron este producto.", html);
            Assert.Contains("Solo podés reseñar productos que hayas comprado y recibido.", html);
            Assert.False(_app.WithDb(ctx => ctx.ResenasProducto.Any(
                r => r.UsuarioId == ids.UsuarioId && r.ProductoId == ids.ProductoId)));
        }

        [Fact]
        public async Task Guardar_YaResenado_ActualizaLaMismaFila()
        {
            _app.ResetMocks();
            var ids = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]);
                TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado);
                TestDatabase.SeedResena(ctx, usuario, producto, 3, "Regular");
                return (UsuarioId: usuario.UsuarioId, ProductoId: producto.ProductoId);
            });
            var client = _app.CreateClientAs(ids.UsuarioId);
            var token = await ObtenerToken(client, ids.ProductoId);

            var respuesta = await Guardar(client, token, ids.ProductoId, 5, "Mejoró mucho");

            Assert.Equal(HttpStatusCode.Found, respuesta.StatusCode);
            var resena = _app.WithDb(ctx => ctx.ResenasProducto.Single(
                r => r.UsuarioId == ids.UsuarioId && r.ProductoId == ids.ProductoId));
            Assert.Equal(5, resena.Puntuacion);
            Assert.Equal("Mejoró mucho", resena.Comentario);
            Assert.NotNull(resena.FechaEdicion);
            Assert.Equal(1, _app.WithDb(ctx => ctx.ResenasProducto.Count(
                r => r.UsuarioId == ids.UsuarioId && r.ProductoId == ids.ProductoId)));

            var ficha = await client.GetAsync($"/Productos/Detalles?id={ids.ProductoId}");
            var html = WebUtility.HtmlDecode(await ficha.Content.ReadAsStringAsync());
            Assert.Contains("Tu reseña se actualizó correctamente.", html);
            Assert.Contains("Mejoró mucho", html);

            // El formulario queda precargado con la reseña propia: radio de la
            // puntuación marcado y comentario dentro del textarea.
            Assert.Matches("id=\"puntuacion-5\"[^>]*checked", html);
            Assert.DoesNotMatch("id=\"puntuacion-3\"[^>]*checked", html);
            Assert.Matches("<textarea[^>]*>Mejoró mucho</textarea>", html);
        }

        [Fact]
        public async Task Guardar_Anonimo_RechazadoSinSesion()
        {
            _app.ResetMocks();
            var productoId = _app.WithDb(ctx =>
                TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]).ProductoId);
            var client = _app.CreateAnonymousClient();

            var respuesta = await Guardar(client, null, productoId, 5, "Anónimo");

            // El host de test resuelve el challenge con 401; en producción el
            // cookie auth redirige al login. Lo que fija el test es el rechazo.
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        }

        [Fact]
        public async Task Guardar_SinTokenAntiforgery_BadRequest()
        {
            _app.ResetMocks();
            var ids = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx);
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Resenable-" + Guid.NewGuid().ToString("N")[..8]);
                TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                    estado: EstadoPedido.Entregado, estadoPago: EstadoPago.Aprobado);
                return (UsuarioId: usuario.UsuarioId, ProductoId: producto.ProductoId);
            });
            var client = _app.CreateClientAs(ids.UsuarioId);

            var respuesta = await Guardar(client, null, ids.ProductoId, 5, "Sin token");

            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
            Assert.False(_app.WithDb(ctx => ctx.ResenasProducto.Any(
                r => r.UsuarioId == ids.UsuarioId && r.ProductoId == ids.ProductoId)));
        }
    }
}
