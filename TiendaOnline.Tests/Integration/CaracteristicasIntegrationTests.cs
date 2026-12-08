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
    /// ABM de características y ficha pública de punta a punta contra la app
    /// real: el panel muestra los campos de la categoría elegida, el alta con
    /// antiforgery graba, el JSON que consume el formulario de producto trae
    /// el valor actual, y la ficha muestra la tabla solo cuando hay valores.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class CaracteristicasIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public CaracteristicasIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
        {
            var coincidencia = Regex.Match(
                html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

            Assert.True(coincidencia.Success, "La página no renderizó el token de antiforgery.");
            return coincidencia.Groups[1].Value;
        }

        private static int SembrarAdmin(TestApp app, string sufijo)
        {
            return app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, $"car-{sufijo}-{Guid.NewGuid():N}@test.local", Rol.Administrador).UsuarioId);
        }

        [Fact]
        public async Task Index_Admin_MuestraLosCamposDeLaCategoriaSeleccionada()
        {
            _app.ResetMocks();
            var (categoriaId, otraId) = _app.WithDb(ctx =>
            {
                var categoria = TestDatabase.SeedCategoria(ctx, "Categoria campos");
                var otra = TestDatabase.SeedCategoria(ctx, "Categoria otra");
                TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket integ");
                TestDatabase.SeedCaracteristicaCategoria(ctx, otra.CategoriaId, "Memoria integ");
                return (categoria.CategoriaId, otra.CategoriaId);
            });
            var idAdmin = SembrarAdmin(_app, "index");

            var client = _app.CreateClientAs(idAdmin, new[] { "Administrador" });
            var response = await client.GetAsync($"/admin/caracteristicas?categoriaId={categoriaId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Socket integ", html);
            Assert.DoesNotContain("Memoria integ", html);
        }

        [Fact]
        public async Task Crear_PostConAntiforgery_GuardaElCampo()
        {
            _app.ResetMocks();
            var categoriaId = _app.WithDb(ctx => TestDatabase.SeedCategoria(ctx, "Categoria alta").CategoriaId);
            var idAdmin = SembrarAdmin(_app, "crear");

            var client = _app.CreateClientAs(idAdmin, new[] { "Administrador" });
            var page = await client.GetAsync($"/admin/caracteristicas?categoriaId={categoriaId}");
            var token = ExtraerTokenAntiforgery(await page.Content.ReadAsStringAsync());

            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["CategoriaId"] = categoriaId.ToString(),
                ["Nombre"] = "  Socket creado  ",
                ["Orden"] = "3"
            };
            var response = await client.PostAsync("/admin/caracteristicas/Crear", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/admin/caracteristicas", response.Headers.Location?.ToString() ?? string.Empty);

            var campo = _app.WithDb(ctx =>
                ctx.CaracteristicasCategoria.AsNoTracking().Single(c => c.CategoriaId == categoriaId));
            Assert.Equal("Socket creado", campo.Nombre);
            Assert.Equal(3, campo.Orden);
        }

        [Fact]
        public async Task Index_UsuarioComun_403()
        {
            _app.ResetMocks();
            var idUsuario = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, $"car-comun-{Guid.NewGuid():N}@test.local").UsuarioId);

            var client = _app.CreateClientAs(idUsuario, new[] { "Usuario" });
            var response = await client.GetAsync("/admin/caracteristicas");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task PorCategoria_TraeLosCamposConElValorDelProducto()
        {
            _app.ResetMocks();
            var (categoriaId, productoId, socketId) = _app.WithDb(ctx =>
            {
                var producto = TestDatabase.SeedProducto(ctx);
                var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket", orden: 1);
                TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Memoria", orden: 2);
                ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                    Valor = "AM5"
                });
                ctx.SaveChanges();
                return (producto.CategoriaId, producto.ProductoId, socket.CaracteristicaCategoriaId);
            });
            var idAdmin = SembrarAdmin(_app, "json");

            var client = _app.CreateClientAs(idAdmin, new[] { "Administrador" });
            var response = await client.GetAsync(
                $"/admin/caracteristicas/PorCategoria?categoriaId={categoriaId}&productoId={productoId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var campos = json.RootElement.EnumerateArray().ToList();
            Assert.Equal(2, campos.Count);

            var socket = campos.Single(c => c.GetProperty("caracteristicaCategoriaId").GetInt32() == socketId);
            Assert.Equal("Socket", socket.GetProperty("nombre").GetString());
            Assert.Equal("AM5", socket.GetProperty("valor").GetString());
            Assert.Equal(JsonValueKind.Null,
                campos.Single(c => c.GetProperty("nombre").GetString() == "Memoria").GetProperty("valor").ValueKind);
        }

        [Fact]
        public async Task AgregarProducto_PostInvalido_ConservaLosValoresTipeadosEnElFormulario()
        {
            _app.ResetMocks();
            var (categoriaId, campoId) = _app.WithDb(ctx =>
            {
                var categoria = TestDatabase.SeedCategoria(ctx, "Categoria form producto");
                var campo = TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket form");
                return (categoria.CategoriaId, campo.CaracteristicaCategoriaId);
            });
            var idAdmin = SembrarAdmin(_app, "form-producto");

            var client = _app.CreateClientAs(idAdmin, new[] { "Administrador" });
            var page = await client.GetAsync("/admin/productos/AgregarProducto");
            var token = ExtraerTokenAntiforgery(await page.Content.ReadAsStringAsync());

            // Nombre vacío: el POST vuelve a renderizar el formulario y el JSON
            // del atributo tiene que conservar lo que el usuario había tipeado.
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Nombre"] = "",
                ["Descripcion"] = "Descripción",
                ["Precio"] = "100",
                ["Stock"] = "3",
                ["CategoriaId"] = categoriaId.ToString(),
                ["Caracteristicas[0].CaracteristicaCategoriaId"] = campoId.ToString(),
                ["Caracteristicas[0].Valor"] = "AM5 tipeado",
                ["CaracteristicasCargadas"] = "true"
            };
            var response = await client.PostAsync("/admin/productos/AgregarProducto", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            var atributo = Regex.Match(html, "data-valores-iniciales=\"([^\"]*)\"");
            Assert.True(atributo.Success, "El formulario no renderizó data-valores-iniciales.");

            var json = System.Net.WebUtility.HtmlDecode(atributo.Groups[1].Value);
            using var documento = JsonDocument.Parse(json);
            var item = Assert.Single(documento.RootElement.EnumerateArray());
            Assert.Equal(campoId, item.GetProperty("caracteristicaCategoriaId").GetInt32());
            Assert.Equal("AM5 tipeado", item.GetProperty("valor").GetString());
        }

        [Fact]
        public async Task FichaPublica_ConValores_MuestraEspecificaciones()
        {
            _app.ResetMocks();
            var (productoId, nombreCampo, valor) = _app.WithDb(ctx =>
            {
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Producto con ficha");
                var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket ficha", orden: 1);
                ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                    Valor = "AM5 ficha"
                });
                ctx.SaveChanges();
                return (producto.ProductoId, socket.Nombre, "AM5 ficha");
            });

            var response = await _app.CreateClient().GetAsync($"/Productos/Detalles?id={productoId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Especificaciones técnicas", html);
            Assert.Contains(nombreCampo, html);
            Assert.Contains(valor, html);
        }

        [Fact]
        public async Task FichaPublica_SinValores_NoMuestraLaSeccion()
        {
            _app.ResetMocks();
            var productoId = _app.WithDb(ctx =>
            {
                var producto = TestDatabase.SeedProducto(ctx, nombre: "Producto sin ficha");
                TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket vacío");
                return producto.ProductoId;
            });

            var response = await _app.CreateClient().GetAsync($"/Productos/Detalles?id={productoId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Especificaciones técnicas", html);
            Assert.DoesNotContain("Socket vacío", html);
        }
    }
}
