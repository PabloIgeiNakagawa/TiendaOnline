using Tesoreria.Application.Conciliacion;

namespace Tesoreria.Tests.Application
{
    /// <summary>
    /// Parser puro de los CSV de conciliación: separador y decimales mezclados,
    /// cabeceras con alias, campos entrecomillados y rechazo del lote entero
    /// ante cualquier fila ilegible (con la línea exacta del error).
    /// </summary>
    public class CsvDeMovimientosTests
    {
        private static readonly CsvDeMovimientos Sut = new();

        [Fact]
        public void Parsear_MercadoPagoConComaYDecimalPunto_LeeFechaReferenciaMontoYDescripcion()
        {
            const string contenido =
                "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT,DESCRIPTION\n" +
                "2026-12-01,MP-123,1234.56,Venta online\n" +
                "2026-12-02,MP-124,987.00,\"Venta, con coma\"\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.True(resultado.EsValido);
            Assert.Equal(2, resultado.FilasLeidas);
            Assert.Equal(2, resultado.Movimientos.Count);

            var primero = resultado.Movimientos[0];
            Assert.Equal(new DateTime(2026, 12, 1), primero.Fecha);
            Assert.Equal("MP-123", primero.Referencia);
            Assert.Equal(1234.56m, primero.Monto);
            Assert.Equal("Venta online", primero.Descripcion);

            Assert.Equal("Venta, con coma", resultado.Movimientos[1].Descripcion);
        }

        [Fact]
        public void Parsear_BancoConPuntoYComaYComaDecimal_LeeElLote()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE;CONCEPTO\n" +
                "01/12/2026;TRF-001;1.234,56;Transferencia cliente\n" +
                "02/12/2026;TRF-002;987,00;\"Pago; especial\"\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.True(resultado.EsValido);
            Assert.Equal(2, resultado.Movimientos.Count);
            Assert.Equal(1234.56m, resultado.Movimientos[0].Monto);
            Assert.Equal(new DateTime(2026, 12, 1), resultado.Movimientos[0].Fecha);
            Assert.Equal("Pago; especial", resultado.Movimientos[1].Descripcion);
        }

        [Fact]
        public void Parsear_SinReferenciaNiDescripcion_ImportaIgualConCamposVacios()
        {
            const string contenido =
                "DATE,SETTLEMENT_NET_AMOUNT\n" +
                "2026-12-01,1500\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.True(resultado.EsValido);
            Assert.Equal(string.Empty, resultado.Movimientos[0].Referencia);
            Assert.Null(resultado.Movimientos[0].Descripcion);
            Assert.Equal(1500m, resultado.Movimientos[0].Monto);
        }

        [Fact]
        public void Parsear_ConBomYCrLf_LeeLaCabecera()
        {
            const string contenido = "\uFEFFDATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\r\n2026-12-01,MP-1,10.00\r\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.True(resultado.EsValido);
            Assert.Equal("MP-1", resultado.Movimientos[0].Referencia);
        }

        [Fact]
        public void Parsear_ArchivoVacio_DevuelveErrorSinFilas()
        {
            var resultado = Sut.Parsear("   \n \n", FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Empty(resultado.Movimientos);
            Assert.Equal(0, resultado.FilasLeidas);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains("vacío"));
        }

        [Fact]
        public void Parsear_SoloCabecera_DevuelveErrorSinMovimientos()
        {
            var resultado = Sut.Parsear("DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT", FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Empty(resultado.Movimientos);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains("no tiene movimientos"));
        }

        [Fact]
        public void Parsear_CabeceraSinFecha_DevuelveErrorEnLaLinea1()
        {
            const string contenido =
                "SOURCE_ID,SETTLEMENT_NET_AMOUNT\n" +
                "MP-1,10.00\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Empty(resultado.Movimientos);
            var error = Assert.Single(resultado.Errores);
            Assert.Equal(1, error.Linea);
            Assert.Contains("fecha", error.Detalle);
        }

        [Fact]
        public void Parsear_CabeceraSinImporte_DevuelveErrorEnLaLinea1()
        {
            const string contenido =
                "DATE,SOURCE_ID\n" +
                "2026-12-01,MP-1\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            var error = Assert.Single(resultado.Errores);
            Assert.Equal(1, error.Linea);
            Assert.Contains("importe", error.Detalle);
        }

        [Fact]
        public void Parsear_SeparadorNoDetectable_DevuelveError()
        {
            var resultado = Sut.Parsear("DATE SOURCE_ID SETTLEMENT_NET_AMOUNT", FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains("separador"));
        }

        [Fact]
        public void Parsear_FechaInvalida_ReportaLaLineaYNoValidaElLote()
        {
            const string contenido =
                "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\n" +
                "2026-12-01,MP-1,10.00\n" +
                "31/31/2026,MP-2,20.00\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Single(resultado.Movimientos);
            var error = Assert.Single(resultado.Errores);
            Assert.Equal(3, error.Linea);
            Assert.Contains("Fecha inválida", error.Detalle);
        }

        [Fact]
        public void Parsear_ImporteInvalido_ReportaLaLinea()
        {
            const string contenido =
                "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\n" +
                "2026-12-01,MP-1,abc\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            var error = Assert.Single(resultado.Errores);
            Assert.Equal(2, error.Linea);
            Assert.Contains("Importe inválido", error.Detalle);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-25,50")]
        public void Parsear_ImporteNoPositivo_RechazaLaFila(string monto)
        {
            var contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                $"01/12/2026;TRF-1;{monto}\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.False(resultado.EsValido);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains("mayor a cero"));
        }

        [Fact]
        public void Parsear_ComillaSinCerrar_ReportaLaLinea()
        {
            const string contenido =
                "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT,DESCRIPTION\n" +
                "2026-12-01,MP-1,10.00,\"sin cerrar\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Contains(resultado.Errores, e => e.Linea == 2 && e.Detalle.Contains("comilla"));
        }

        [Fact]
        public void Parsear_MasDelMaximoDeFilas_RechazaElLote()
        {
            var lineas = new List<string> { "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT" };

            for (var i = 0; i < CsvDeMovimientos.MaximoFilas + 1; i++)
                lineas.Add($"2026-12-01,MP-{i},10.00");

            var resultado = Sut.Parsear(string.Join('\n', lineas), FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains(CsvDeMovimientos.MaximoFilas.ToString()));
        }

        [Fact]
        public void Parsear_ReferenciaMuyLarga_RechazaLaFila()
        {
            var referencia = new string('X', 101);
            var contenido =
                "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\n" +
                $"2026-12-01,{referencia},10.00\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.MercadoPago);

            Assert.False(resultado.EsValido);
            Assert.Contains(resultado.Errores, e => e.Detalle.Contains("100 caracteres"));
        }

        [Fact]
        public void Parsear_ImporteConMilesSinDecimales_LeeElEntero()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                "01/12/2026;TRF-1;1.234.567\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.True(resultado.EsValido);
            Assert.Equal(1234567m, resultado.Movimientos[0].Monto);
        }

        [Fact]
        public void Parsear_MilesConUnSoloGrupo_LeeElEntero()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                "01/12/2026;TRF-1;1.234\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.True(resultado.EsValido);
            Assert.Equal(1234m, resultado.Movimientos[0].Monto);
        }

        [Fact]
        public void Parsear_ImporteConTresDecimalesSinMiles_NoLoMultiplicaPorMil()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                "01/12/2026;TRF-1;1500.750\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.True(resultado.EsValido);
            Assert.Equal(1500.75m, resultado.Movimientos[0].Monto);
        }

        [Fact]
        public void Parsear_CeroConTresDecimales_NoLoLeeComoMiles()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                "01/12/2026;TRF-1;0.500\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.True(resultado.EsValido);
            Assert.Equal(0.5m, resultado.Movimientos[0].Monto);
        }

        [Fact]
        public void Parsear_ImporteConTresDecimalesSignificativos_RechazaLaFila()
        {
            const string contenido =
                "FECHA;COMPROBANTE;IMPORTE\n" +
                "01/12/2026;TRF-1;1500.755\n";

            var resultado = Sut.Parsear(contenido, FormatoCsv.Banco);

            Assert.False(resultado.EsValido);
            var error = Assert.Single(resultado.Errores);
            Assert.Equal(2, error.Linea);
            Assert.Contains("Importe inválido", error.Detalle);
        }
    }
}
