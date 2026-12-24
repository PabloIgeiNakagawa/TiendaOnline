using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Tesoreria.Web.Controllers;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Integration
{
    /// <summary>
    /// SSO desde la tienda contra la app real: el token firmado abre la cookie
    /// del backoffice, la cookie alcanza para la API sin X-Api-Key y un token
    /// inválido no deja sesión. La clave compartida sigue funcionando en paralelo.
    /// </summary>
    public class SsoIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public SsoIntegrationTests(TestApp app) => _app = app;

        private static string Firmar(string payload, string clave = TestApp.ApiKey)
        {
            var payloadCodificado = Base64Url(Encoding.UTF8.GetBytes(payload));
            var firma = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(clave),
                Encoding.UTF8.GetBytes(payloadCodificado));
            return $"{payloadCodificado}.{Base64Url(firma)}";
        }

        private static string TokenValido()
            => Firmar(JsonSerializer.Serialize(new
            {
                jti = Guid.NewGuid().ToString("N"),
                sub = 7,
                nombre = "Pablo",
                email = "p@test.com",
                rol = "Aprobador",
                exp = DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds()
            }));

        [Fact]
        public async Task Sso_TokenValido_AbreSesionYRedirectAlPanel()
        {
            using var client = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            var response = await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido())}");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/", response.Headers.Location?.ToString());

            var me = await client.GetFromJsonAsync<UsuarioSesionDto>("/api/auth/me");
            Assert.NotNull(me);
            Assert.Equal("Pablo", me.Nombre);
            Assert.Equal("Aprobador", me.Rol);
            Assert.Equal(TestApp.TiendaUrl, me.TiendaUrl);
        }

        [Fact]
        public async Task Sso_TokenInvalido_NoAbreSesion()
        {
            using var client = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            var response = await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido() + "x")}");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/sin-acceso", response.Headers.Location?.ToString());

            var me = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        }

        [Fact]
        public async Task Api_ConCookieDelSso_PasaSinApiKey()
        {
            using var client = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido())}");

            var response = await client.GetAsync("/api/balance");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public async Task Api_SinCookieNiClave_SigueRechazando()
        {
            using var client = _app.CreateClient();

            var response = await client.GetAsync("/api/balance");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Sso_TokenReusado_ElSegundoIntentoNoAbreSesion()
        {
            var token = TokenValido();
            using var primero = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
            var primera = await primero.GetAsync($"/sso?token={Uri.EscapeDataString(token)}");
            Assert.Equal(HttpStatusCode.Redirect, primera.StatusCode);
            Assert.Equal("/", primera.Headers.Location?.ToString());

            using var segundo = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
            var reintento = await segundo.GetAsync($"/sso?token={Uri.EscapeDataString(token)}");
            Assert.Equal(HttpStatusCode.Redirect, reintento.StatusCode);
            Assert.Equal("/sin-acceso", reintento.Headers.Location?.ToString());

            var me = await segundo.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        }

        [Fact]
        public async Task Sso_Y_Api_NoSeCachean()
        {
            using var client = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            var valido = await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido())}");
            Assert.Contains("no-store", valido.Headers.CacheControl?.ToString() ?? "");

            var invalido = await client.GetAsync("/sso");
            Assert.Contains("no-store", invalido.Headers.CacheControl?.ToString() ?? "");

            using var api = _app.CreateClienteAutenticado();
            var balance = await api.GetAsync("/api/balance");
            Assert.Contains("no-store", balance.Headers.CacheControl?.ToString() ?? "");
        }

        [Fact]
        public async Task Sitio_EmiteCabecerasDeSeguridad()
        {
            using var client = _app.CreateClient();

            var response = await client.GetAsync("/health");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());

            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("script-src 'self'", csp);
            Assert.Contains("style-src 'self' 'unsafe-inline' https://fonts.googleapis.com", csp);
            Assert.Contains("font-src 'self' https://fonts.gstatic.com", csp);
            Assert.Contains("object-src 'none'", csp);
            Assert.Contains("frame-ancestors 'none'", csp);
            Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", csp);

            // Fuera de Development sobre HTTPS el backoffice anuncia HSTS
            // (localhost queda excluido por el propio middleware de HSTS).
            using var https = _app.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://tesoreria.test")
            });
            var seguro = await https.GetAsync("/health");
            Assert.Contains("max-age", seguro.Headers.GetValues("Strict-Transport-Security").Single());
        }

        [Fact]
        public async Task Sso_ExcedeElLimitePorIp_Devuelve429()
        {
            using var app = _app.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, config) =>
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["RateLimiting:SsoPermitLimit"] = "1"
                    })));
            using var client = app.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            var primero = await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido())}");
            Assert.Equal(HttpStatusCode.Redirect, primero.StatusCode);

            var segundo = await client.GetAsync($"/sso?token={Uri.EscapeDataString(TokenValido())}");
            Assert.Equal(HttpStatusCode.TooManyRequests, segundo.StatusCode);
            Assert.Contains("no-store", segundo.Headers.CacheControl?.ToString() ?? "");
        }

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
    }
}
