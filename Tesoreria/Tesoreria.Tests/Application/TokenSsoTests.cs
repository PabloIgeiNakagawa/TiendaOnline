using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tesoreria.Application.Common;

namespace Tesoreria.Tests.Application
{
    /// <summary>
    /// Token del SSO: solo una firma válida, vigente y con identidad completa
    /// abre la sesión. Cualquier alteración (payload, clave, expiración) devuelve
    /// null y el backoffice queda cerrado.
    /// </summary>
    public class TokenSsoTests
    {
        private const string Clave = "clave-compartida";

        private static string Firmar(string payload, string clave = Clave)
        {
            var payloadCodificado = Base64Url(Encoding.UTF8.GetBytes(payload));
            var firma = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(clave),
                Encoding.UTF8.GetBytes(payloadCodificado));
            return $"{payloadCodificado}.{Base64Url(firma)}";
        }

        private static string PayloadValido(long exp, int sub = 7)
            => JsonSerializer.Serialize(new
            {
                jti = "nonce-123",
                sub,
                nombre = "Pablo",
                email = "p@test.com",
                rol = "Aprobador",
                exp
            });

        private static long EnDosMinutos => DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds();

        [Fact]
        public void Validar_TokenValido_DevuelveLaIdentidad()
        {
            var exp = EnDosMinutos;
            var token = Firmar(PayloadValido(exp));

            var claims = TokenSso.Validar(token, Clave);

            Assert.NotNull(claims);
            Assert.Equal(7, claims.UsuarioId);
            Assert.Equal("Pablo", claims.Nombre);
            Assert.Equal("p@test.com", claims.Email);
            Assert.Equal("Aprobador", claims.Rol);
            Assert.Equal("nonce-123", claims.TokenId);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(exp), claims.Expiracion);
        }

        [Fact]
        public void Validar_TokenVencido_DevuelveNull()
        {
            var ahora = DateTimeOffset.UtcNow;
            var token = Firmar(PayloadValido(ahora.AddSeconds(-1).ToUnixTimeSeconds()));

            Assert.Null(TokenSso.Validar(token, Clave, ahora));
        }

        [Fact]
        public void Validar_FirmaConOtraClave_DevuelveNull()
        {
            var token = Firmar(PayloadValido(EnDosMinutos), clave: "otra-clave");

            Assert.Null(TokenSso.Validar(token, Clave));
        }

        [Fact]
        public void Validar_PayloadAlterado_DevuelveNull()
        {
            var token = Firmar(PayloadValido(EnDosMinutos));
            var partes = token.Split('.');
            var otroPayload = Base64Url(Encoding.UTF8.GetBytes(PayloadValido(EnDosMinutos, sub: 99)));
            var alterado = $"{otroPayload}.{partes[1]}";

            Assert.Null(TokenSso.Validar(alterado, Clave));
        }

        [Theory]
        [InlineData("")]
        [InlineData("sin-punto")]
        [InlineData("a.b.c")]
        [InlineData("no-es-base64!!!.firma")]
        public void Validar_FormatoInvalido_DevuelveNull(string token)
        {
            Assert.Null(TokenSso.Validar(token, Clave));
        }

        [Fact]
        public void Validar_SinClaveConfigurada_DevuelveNull()
        {
            var token = Firmar(PayloadValido(EnDosMinutos));

            Assert.Null(TokenSso.Validar(token, ""));
        }

        [Fact]
        public void Validar_SinRol_DevuelveNull()
        {
            var payload = JsonSerializer.Serialize(new
            {
                jti = "nonce-123",
                sub = 1,
                nombre = "Pablo",
                email = "p@test.com",
                exp = EnDosMinutos
            });

            Assert.Null(TokenSso.Validar(Firmar(payload), Clave));
        }

        [Fact]
        public void Validar_SinJti_DevuelveNull()
        {
            var payload = JsonSerializer.Serialize(new
            {
                sub = 1,
                nombre = "Pablo",
                email = "p@test.com",
                rol = "Aprobador",
                exp = EnDosMinutos
            });

            Assert.Null(TokenSso.Validar(Firmar(payload), Clave));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void Validar_JtiVacio_DevuelveNull(string? jti)
        {
            var payload = JsonSerializer.Serialize(new
            {
                jti,
                sub = 1,
                nombre = "Pablo",
                email = "p@test.com",
                rol = "Aprobador",
                exp = EnDosMinutos
            });

            Assert.Null(TokenSso.Validar(Firmar(payload), Clave));
        }

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
    }
}
