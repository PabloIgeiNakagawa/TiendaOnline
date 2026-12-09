using TiendaOnline.Application.Seguridad;
using Xunit;

namespace TiendaOnline.Tests.Services.Seguridad
{
    /// <summary>
    /// TOTP contra los vectores del RFC 6238 (apéndice B, SHA-1): fija el
    /// algoritmo sin depender de una librería externa. La ventana acepta ±1
    /// período y rechaza formatos que no son de 6 dígitos.
    /// </summary>
    public class TotpTests
    {
        // Base32 de la semilla ASCII "12345678901234567890" del RFC.
        private const string SecretoRfc = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

        [Theory]
        [InlineData(59, "287082")]
        [InlineData(1111111109, "081804")]
        [InlineData(1111111111, "050471")]
        [InlineData(1234567890, "005924")]
        [InlineData(2000000000, "279037")]
        [InlineData(20000000000, "353130")]
        public void GenerarCodigoActual_VectoresDelRfc_Coinciden(long unix, string esperado)
        {
            var codigo = Totp.GenerarCodigoActual(SecretoRfc, DateTimeOffset.FromUnixTimeSeconds(unix));

            Assert.Equal(esperado, codigo);
        }

        [Fact]
        public void CodigoValido_CodigoDelPeriodoActual_True()
        {
            var ahora = DateTimeOffset.FromUnixTimeSeconds(1111111109);
            var codigo = Totp.GenerarCodigoActual(SecretoRfc, ahora);

            Assert.True(Totp.CodigoValido(SecretoRfc, codigo, ahora));
        }

        [Fact]
        public void CodigoValido_UnPeriodoAntes_TruePorVentana()
        {
            var ahora = DateTimeOffset.FromUnixTimeSeconds(1111111109);
            var anterior = Totp.GenerarCodigoActual(SecretoRfc, ahora.AddSeconds(-30));

            Assert.True(Totp.CodigoValido(SecretoRfc, anterior, ahora));
        }

        [Fact]
        public void CodigoValido_DosPeriodosAntes_False()
        {
            var ahora = DateTimeOffset.FromUnixTimeSeconds(1111111109);
            var viejo = Totp.GenerarCodigoActual(SecretoRfc, ahora.AddSeconds(-90));

            Assert.False(Totp.CodigoValido(SecretoRfc, viejo, ahora));
        }

        [Theory]
        [InlineData("12345")]
        [InlineData("1234567")]
        [InlineData("abcdef")]
        [InlineData("")]
        public void CodigoValido_FormatoInvalido_False(string codigo)
        {
            Assert.False(Totp.CodigoValido(SecretoRfc, codigo, DateTimeOffset.FromUnixTimeSeconds(59)));
        }

        [Fact]
        public void GenerarSecreto_Base32De32Caracteres_AleatorioEntreLlamadas()
        {
            var primero = Totp.GenerarSecreto();
            var segundo = Totp.GenerarSecreto();

            Assert.Equal(32, primero.Length);
            Assert.All(primero, c => Assert.Contains(c, "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"));
            Assert.NotEqual(primero, segundo);
        }

        [Fact]
        public void GenerarUri_IncluyeSecretoEmisorYCuenta()
        {
            var uri = Totp.GenerarUri("ABC234", "admin@test.local");

            Assert.StartsWith("otpauth://totp/", uri);
            Assert.Contains("secret=ABC234", uri);
            Assert.Contains("issuer=TiendaOnline", uri);
            Assert.Contains(Uri.EscapeDataString("TiendaOnline:admin@test.local"), uri);
        }
    }
}
