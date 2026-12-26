using System.Net;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Coherencia entre el panel y el front: la landing muestra el umbral real de
    /// envío gratis (o no promete envío gratis si está deshabilitado), los CTAs
    /// apuntan a rutas reales, el footer sale de AppSettings y la card de contacto
    /// muestra los canales configurados.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class FrontCoherenciaIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public FrontCoherenciaIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private void Configurar(string key, string value)
            => _app.Settings.Setup(x => x.GetValue(key, It.IsAny<string>())).Returns(value);

        private async Task<string> GetHtmlAsync(string url)
        {
            var client = _app.CreateAnonymousClient();
            var respuesta = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            // Razor HTML-encodea no-ASCII y '+': se compara sobre el texto visible.
            return WebUtility.HtmlDecode(await respuesta.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Home_SinUmbralConfigurado_NoPrometeEnvioGratis()
        {
            _app.ResetMocks();

            var html = await GetHtmlAsync("/");

            Assert.DoesNotContain("Envío gratis en compras", html);
            Assert.DoesNotContain("Compras desde $", html);
            Assert.Contains("Envíos a todo el país", html);
        }

        [Fact]
        public async Task Home_ConUmbralEntero_MuestraLaCifraEnEsAR()
        {
            _app.ResetMocks();
            Configurar(AppSettingsKeys.EnviosEnvioGratisDesde, "50000");

            var html = await GetHtmlAsync("/");

            Assert.Contains("Envío gratis en compras desde $50.000", html);
            Assert.Contains("Retiro en local", html);
            Assert.DoesNotContain("+$50.000", html);
        }

        [Fact]
        public async Task Home_ConUmbralDecimal_MuestraLaCifraConDecimales()
        {
            _app.ResetMocks();
            Configurar(AppSettingsKeys.EnviosEnvioGratisDesde, "50000.5");

            var html = await GetHtmlAsync("/");

            Assert.Contains("Envío gratis en compras desde $50.000,50", html);
        }

        [Fact]
        public async Task Home_CTAsApuntanARutasReales()
        {
            _app.ResetMocks();

            var html = await GetHtmlAsync("/");

            foreach (var anchorMuerto in new[]
            {
                "href=\"#productos\"", "href=\"#ofertas\"", "href=\"#gpus\"", "href=\"#comparar\"",
                "href=\"#perifericos\"", "href=\"#monitores\"", "href=\"#contacto\""
            })
            {
                Assert.DoesNotContain(anchorMuerto, html);
            }

            Assert.DoesNotContain("Ver Ofertas", html);
            Assert.Contains("href=\"/Productos\"", html);
            Assert.Contains("Chatear ahora", html);
            // Sin WhatsApp configurado el CTA de asesoría cae en la página de contacto real.
            Assert.Contains("href=\"/Soporte/Contacto\"", html);
        }

        [Fact]
        public async Task Home_ConWhatsapp_ChatearAhoraAbreWhatsApp()
        {
            _app.ResetMocks();
            Configurar(AppSettingsKeys.TiendaWhatsapp, "+54 9 11 5555-1234");

            var html = await GetHtmlAsync("/");

            Assert.Contains("href=\"https://wa.me/5491155551234\"", html);
            Assert.Contains("Chatear ahora", html);
        }

        [Fact]
        public async Task Home_MuestraCategoriasYProductosRealesDelCatalogo()
        {
            _app.ResetMocks();
            var sufijo = Guid.NewGuid().ToString("N")[..8];
            var nombreCategoria = $"000 Home Cat {sufijo}";
            var nombreSubcategoria = $"Sub Home {sufijo}";
            var nombreProducto = $"000 Home Prod {sufijo}";
            var categoriaId = 0;
            var productoId = 0;

            _app.WithDb(ctx =>
            {
                var categoria = TestDatabase.SeedCategoria(ctx, nombreCategoria);
                categoriaId = categoria.CategoriaId;
                var subcategoria = TestDatabase.SeedCategoria(ctx, nombreSubcategoria, categoriaId);
                var producto = TestDatabase.SeedProducto(ctx, precio: 200000m, stock: 3,
                    nombre: nombreProducto, categoriaId: subcategoria.CategoriaId);
                productoId = producto.ProductoId;
                TestDatabase.SeedOferta(ctx, producto, precioOferta: 150000m);
                return 0;
            });

            var html = await GetHtmlAsync("/");

            Assert.Contains(nombreCategoria, html);
            Assert.Contains(nombreSubcategoria, html);
            Assert.Contains($"href=\"/Productos?categoriaId={categoriaId}\"", html);
            Assert.Contains(nombreProducto, html);
            Assert.Contains($"href=\"/Productos/Detalles?id={productoId}\"", html);
            Assert.Contains("$150.000", html);
            Assert.Contains("$200.000", html);
            Assert.Contains("-25%", html);
        }

        [Fact]
        public async Task Home_NoMuestraEstadisticasNiPromesasInventadas()
        {
            _app.ResetMocks();

            var html = await GetHtmlAsync("/");

            foreach (var claim in new[]
            {
                "500+", "10K+", "250+ productos", "180+ productos", "120+ productos", "200+ productos",
                "12 Cuotas", "Soporte 24/7", "Garantía Oficial", "0ms de latencia"
            })
            {
                Assert.DoesNotContain(claim, html);
            }
        }

        [Fact]
        public async Task Footer_ConSettings_MuestraNombreLinksRealesYContacto()
        {
            _app.ResetMocks();
            var anio = DateTime.Now.Year;
            Configurar(AppSettingsKeys.NombreDelSitio, "Mi Tienda");
            Configurar(AppSettingsKeys.TiendaEmailDeContacto, "hola@mitienda.com");
            Configurar(AppSettingsKeys.TiendaWhatsapp, "+54 9 11 5555-1234");
            Configurar(AppSettingsKeys.TiendaTelefono, "+54 11 4444-0000");
            Configurar(AppSettingsKeys.TiendaHorarioDeAtencion, "Lun a Sáb de 9 a 18");
            Configurar(AppSettingsKeys.UbicacionDireccion, "Av. Siempre Viva 742");
            Configurar(AppSettingsKeys.UbicacionCiudad, "Córdoba");
            Configurar(AppSettingsKeys.UbicacionProvincia, "Córdoba");
            Configurar(AppSettingsKeys.UbicacionCodigoPostal, "5000");

            var html = await GetHtmlAsync("/");

            Assert.Contains($"© {anio} Mi Tienda. Todos los derechos reservados.", html);
            Assert.Contains("href=\"/Terminos\"", html);
            Assert.Contains("Términos y condiciones", html);
            Assert.Contains("href=\"/Soporte/Contacto\"", html);
            Assert.DoesNotContain("Promociones", html);
            Assert.DoesNotContain("TechStore PC", html);
            Assert.Contains("href=\"mailto:hola@mitienda.com\"", html);
            Assert.Contains("href=\"https://wa.me/5491155551234\"", html);
            Assert.Contains("href=\"tel:+541144440000\"", html);
            Assert.Contains("Lun a Sáb de 9 a 18", html);
            Assert.Contains("Av. Siempre Viva 742, Córdoba, Córdoba, 5000", html);
            Assert.Contains("maps.google.com/maps?q=Av.%20Siempre%20Viva%20742", html);
        }

        [Fact]
        public async Task Footer_SinSettings_NoRenderizaContactoNiRedesVacios()
        {
            _app.ResetMocks();

            var html = await GetHtmlAsync("/");

            Assert.DoesNotContain("href=\"mailto:", html);
            Assert.DoesNotContain("href=\"tel:", html);
            Assert.DoesNotContain("wa.me/", html);
            Assert.DoesNotContain("maps.google.com", html);
            Assert.DoesNotContain("Promociones", html);
        }

        [Fact]
        public async Task Contacto_ConSettings_MuestraLaCardDeOtrosCanales()
        {
            _app.ResetMocks();
            Configurar(AppSettingsKeys.TiendaTelefono, "+54 11 4444-0000");
            Configurar(AppSettingsKeys.TiendaEmailDeContacto, "hola@mitienda.com");
            Configurar(AppSettingsKeys.TiendaHorarioDeAtencion, "Lun a Vie de 9 a 18");
            Configurar(AppSettingsKeys.UbicacionDireccion, "Av. Siempre Viva 742");
            Configurar(AppSettingsKeys.UbicacionCiudad, "Rosario");
            Configurar(AppSettingsKeys.UbicacionProvincia, "Santa Fe");

            var html = await GetHtmlAsync("/Soporte/Contacto");

            Assert.Contains("Otros canales", html);
            Assert.Contains("href=\"tel:+541144440000\"", html);
            Assert.Contains("href=\"mailto:hola@mitienda.com\"", html);
            Assert.Contains("Lun a Vie de 9 a 18", html);
            Assert.Contains("Av. Siempre Viva 742, Rosario, Santa Fe", html);
        }

        [Fact]
        public async Task Contacto_SinSettings_NoMuestraOtrosCanales()
        {
            _app.ResetMocks();

            var html = await GetHtmlAsync("/Soporte/Contacto");

            Assert.DoesNotContain("Otros canales", html);
        }

        [Fact]
        public async Task AdminNav_Seo_ApuntaAlGrupoSembradoEnMinuscula()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, $"seo-nav-{Guid.NewGuid():N}@test.local", Rol.Administrador).UsuarioId);
            _app.Settings.Setup(x => x.GetGroupSettingsAsync("Seo", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<SettingDto>());

            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var respuesta = await client.GetAsync("/admin/app-settings/Seo");

            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            var html = await respuesta.Content.ReadAsStringAsync();
            Assert.Contains("/admin/app-settings/Seo", html);
            Assert.DoesNotContain("/admin/app-settings/SEO", html);
        }
    }
}
