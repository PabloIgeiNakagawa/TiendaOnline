using System.Text.RegularExpressions;
using TiendaOnline.Application.TarjetasRegalo;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Contrato del código público de las gift cards: formato TS-XXXX-XXXX-XXXX,
    /// alfabeto sin caracteres ambiguos, normalización tolerante y máscara para listados.
    /// </summary>
    public class CodigoTarjetaRegaloTests
    {
        [Fact]
        public void Generar_FormatoYAlfabetoSinAmbiguos()
        {
            var codigos = Enumerable.Range(0, 100).Select(_ => CodigoTarjetaRegalo.Generar()).ToList();

            var patron = new Regex(@"^TS-[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}-[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}-[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}$");
            Assert.All(codigos, c => Assert.Matches(patron, c));
            Assert.Equal(100, codigos.Distinct().Count());
        }

        [Fact]
        public void Normalizar_AceptaMinusculasEspaciosYSinGuiones()
        {
            Assert.Equal("TS-ABCD-EFGH-JKLM", CodigoTarjetaRegalo.Normalizar("ts-abcd-efgh-jklm"));
            Assert.Equal("TS-ABCD-EFGH-JKLM", CodigoTarjetaRegalo.Normalizar("  TS ABCD EFGH JKLM  "));
            Assert.Equal("TS-ABCD-EFGH-JKLM", CodigoTarjetaRegalo.Normalizar("abcd efgh jklm"));
            Assert.Equal("TS-ABCD-EFGH-JKLM", CodigoTarjetaRegalo.Normalizar("TSABCDEFGHJKLM"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("TS-ABCD")] // largo inválido
        [InlineData("TS-ABCD-EFGH-JKL0")] // contiene 0 (ambiguo)
        [InlineData("TS-ABCD-EFGH-JKLI")] // contiene I (ambiguo)
        [InlineData("TS-ABCD-EFGH-JKLMN")] // sobra un carácter
        public void Normalizar_Invalido_DevuelveNull(string? codigo)
        {
            Assert.Null(CodigoTarjetaRegalo.Normalizar(codigo));
        }

        [Fact]
        public void Enmascarar_MuestraSoloLosUltimosCuatro()
        {
            Assert.Equal("TS-****-****-JKLM", CodigoTarjetaRegalo.Enmascarar("TS-ABCD-EFGH-JKLM"));
            // Acepta el código sin normalizar (minúsculas)
            Assert.Equal("TS-****-****-JKLM", CodigoTarjetaRegalo.Enmascarar("ts-abcd-efgh-jklm"));
        }
    }
}
