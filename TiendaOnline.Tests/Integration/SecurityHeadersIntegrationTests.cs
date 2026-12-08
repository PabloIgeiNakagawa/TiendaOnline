using System.Net;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Cabeceras de seguridad: la CSP deja el JavaScript solo en archivos
    /// propios (sin inline ni orígenes externos), habilita las fuentes de
    /// Google del tema, Cloudinary y los tiles del mapa, y el GPS solo para
    /// el propio sitio (lo usa el repartidor). Hangfire queda afuera: su
    /// dashboard trae scripts y estilos inline propios.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class SecurityHeadersIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public SecurityHeadersIntegrationTests(TestApp app)
        {
            _app = app;
        }

        [Fact]
        public async Task RespuestaHtml_EmiteCspEndurecidaYPermiteElGpsPropio()
        {
            _app.ResetMocks();
            var client = _app.CreateAnonymousClient();

            var respuesta = await client.GetAsync("/");

            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            var csp = respuesta.Headers.GetValues("Content-Security-Policy").Single();

            Assert.Contains("default-src 'self'", csp);
            Assert.Contains("script-src 'self'", csp);
            Assert.DoesNotContain("script-src 'self' https:", csp);
            Assert.Contains("object-src 'none'", csp);
            Assert.Contains("base-uri 'self'", csp);
            Assert.Contains("frame-ancestors 'self'", csp);
            Assert.Contains("form-action 'self'", csp);
            Assert.Contains("https://*.mercadopago.com.ar", csp);
            Assert.Contains("img-src 'self' data: https://res.cloudinary.com https://tile.openstreetmap.org", csp);
            Assert.Contains("style-src 'self' 'unsafe-inline' https://fonts.googleapis.com", csp);
            Assert.Contains("font-src 'self' https://fonts.gstatic.com", csp);
            Assert.Contains("connect-src 'self'", csp);
            Assert.DoesNotContain("apis.datos.gob.ar", csp);

            Assert.Equal("nosniff", respuesta.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("SAMEORIGIN", respuesta.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("geolocation=(self), microphone=(), camera=()",
                respuesta.Headers.GetValues("Permissions-Policy").Single());
        }

        [Fact]
        public async Task DashboardDeHangfire_NoRecibeLaCspDelSitio()
        {
            _app.ResetMocks();
            var client = _app.CreateAnonymousClient();

            var respuesta = await client.GetAsync("/hangfire");

            Assert.False(respuesta.Headers.Contains("Content-Security-Policy"));
        }
    }
}
