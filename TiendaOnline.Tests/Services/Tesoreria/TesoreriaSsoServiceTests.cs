using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TiendaOnline.Application.Common.Settings;
using TiendaOnline.Infrastructure.Services.Tesoreria;

namespace TiendaOnline.Tests.Services.Tesoreria
{
    /// <summary>
    /// El token del SSO es la única llave de entrada al backoffice: se firma con
    /// la clave compartida del outbox, lleva la identidad de la tienda y muere a
    /// los 2 minutos. Sin configuración no se arma URL (nunca una URL abierta).
    /// </summary>
    public class TesoreriaSsoServiceTests
    {
        private const string Clave = "clave-compartida";
        private const string BaseUrl = "https://tesoreria.test";

        private static TesoreriaSsoService Crear(string baseUrl = BaseUrl, string apiKey = Clave)
            => new(Options.Create(new TesoreriaSettings { BaseUrl = baseUrl, ApiKey = apiKey }));

        [Fact]
        public void ArmarUrlDeAcceso_SinBaseUrl_DevuelveNull()
        {
            var sut = Crear(baseUrl: "");

            Assert.Null(sut.ArmarUrlDeAcceso(1, "Pablo", "p@test.com", "Aprobador"));
        }

        [Fact]
        public void ArmarUrlDeAcceso_SinApiKey_DevuelveNull()
        {
            var sut = Crear(apiKey: "");

            Assert.Null(sut.ArmarUrlDeAcceso(1, "Pablo", "p@test.com", "Aprobador"));
        }

        [Fact]
        public void ArmarUrlDeAcceso_ArmaUrlConTokenFirmadoYPayload()
        {
            var url = Crear().ArmarUrlDeAcceso(7, "Pablo", "p@test.com", "Aprobador");

            Assert.NotNull(url);
            Assert.StartsWith($"{BaseUrl}/sso?token=", url);

            var token = Uri.UnescapeDataString(url!.Substring(url.IndexOf("token=", StringComparison.Ordinal) + "token=".Length));
            var partes = token.Split('.');
            Assert.Equal(2, partes.Length);

            using var payload = JsonDocument.Parse(Decodificar(partes[0]));
            Assert.Equal(7, payload.RootElement.GetProperty("sub").GetInt32());
            Assert.Equal("Pablo", payload.RootElement.GetProperty("nombre").GetString());
            Assert.Equal("p@test.com", payload.RootElement.GetProperty("email").GetString());
            Assert.Equal("Aprobador", payload.RootElement.GetProperty("rol").GetString());
            Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("jti").GetString()));
            Assert.True(payload.RootElement.GetProperty("exp").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeSeconds());

            var firmaEsperada = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(Clave),
                Encoding.UTF8.GetBytes(partes[0]));
            Assert.Equal(firmaEsperada, Decodificar(partes[1]));
        }

        [Fact]
        public void ArmarUrlDeAcceso_ConOtraClave_LaFirmaNoCoincide()
        {
            var url = Crear(apiKey: "otra-clave").ArmarUrlDeAcceso(1, "Pablo", "p@test.com", "Aprobador")!;
            var token = Uri.UnescapeDataString(url.Substring(url.IndexOf("token=", StringComparison.Ordinal) + "token=".Length));
            var partes = token.Split('.');

            var firmaConLaClaveCompartida = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(Clave),
                Encoding.UTF8.GetBytes(partes[0]));

            Assert.NotEqual(firmaConLaClaveCompartida, Decodificar(partes[1]));
        }

        [Fact]
        public void ArmarUrlDeAcceso_DosLlamadas_GeneranNoncesDistintos()
        {
            var sut = Crear();

            var primero = sut.ArmarUrlDeAcceso(1, "Pablo", "p@test.com", "Aprobador")!;
            var segundo = sut.ArmarUrlDeAcceso(1, "Pablo", "p@test.com", "Aprobador")!;

            string Jti(string url)
            {
                var token = Uri.UnescapeDataString(url.Substring(url.IndexOf("token=", StringComparison.Ordinal) + "token=".Length));
                using var payload = JsonDocument.Parse(Decodificar(token.Split('.')[0]));
                return payload.RootElement.GetProperty("jti").GetString()!;
            }

            Assert.NotEqual(Jti(primero), Jti(segundo));
        }

        private static byte[] Decodificar(string base64Url)
        {
            var base64 = base64Url.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            return Convert.FromBase64String(base64);
        }
    }
}
