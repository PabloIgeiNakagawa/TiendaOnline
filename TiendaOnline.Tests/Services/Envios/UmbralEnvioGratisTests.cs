using TiendaOnline.Application.Envios;
using Xunit;

namespace TiendaOnline.Tests.Services.Envios
{
    /// <summary>
    /// Lectura única del umbral de envío gratis: la comparten la cotización
    /// (EnvioQueryService) y el texto público de la landing del home.
    /// </summary>
    public class UmbralEnvioGratisTests
    {
        [Theory]
        [InlineData("50000", 50000)]
        [InlineData("50000.5", 50000.5)]
        [InlineData("1200.75", 1200.75)]
        [InlineData("  50000  ", 50000)]
        [InlineData("0", 0)]
        [InlineData("-1", 0)]
        [InlineData("", 0)]
        [InlineData("   ", 0)]
        [InlineData(null, 0)]
        [InlineData("no-es-un-numero", 0)]
        public void Leer_ParseaInvariantYSoloPositivos(string? valor, double esperado)
        {
            Assert.Equal((decimal)esperado, UmbralEnvioGratis.Leer(valor));
        }
    }
}
