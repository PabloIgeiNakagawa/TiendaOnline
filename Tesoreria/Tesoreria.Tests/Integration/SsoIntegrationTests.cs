using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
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

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
    }
}
