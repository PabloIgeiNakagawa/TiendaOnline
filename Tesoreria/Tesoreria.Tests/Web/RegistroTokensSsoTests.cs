using Tesoreria.Web.Security;

namespace Tesoreria.Tests.Web
{
    /// <summary>
    /// Nonce de un solo uso del SSO: el primer uso del jti se acepta y
    /// cualquier repetición se rechaza; cada token nuevo (jti distinto) tiene
    /// su propio permiso una sola vez.
    /// </summary>
    public class RegistroTokensSsoTests
    {
        [Fact]
        public void RegistrarUso_PrimerUso_DevuelveTrue()
        {
            var registro = new RegistroTokensSso();

            Assert.True(registro.RegistrarUso("nonce-1", DateTimeOffset.UtcNow.AddMinutes(2)));
        }

        [Fact]
        public void RegistrarUso_MismoNonceDosVeces_SoloLaPrimeraDevuelveTrue()
        {
            var registro = new RegistroTokensSso();
            var expira = DateTimeOffset.UtcNow.AddMinutes(2);

            Assert.True(registro.RegistrarUso("nonce-1", expira));
            Assert.False(registro.RegistrarUso("nonce-1", expira));
        }

        [Fact]
        public void RegistrarUso_NoncesDistintos_DevuelvenTrue()
        {
            var registro = new RegistroTokensSso();
            var expira = DateTimeOffset.UtcNow.AddMinutes(2);

            Assert.True(registro.RegistrarUso("nonce-1", expira));
            Assert.True(registro.RegistrarUso("nonce-2", expira));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RegistrarUso_SinNonce_DevuelveFalse(string? tokenId)
        {
            var registro = new RegistroTokensSso();

            Assert.False(registro.RegistrarUso(tokenId, DateTimeOffset.UtcNow.AddMinutes(2)));
        }
    }
}
