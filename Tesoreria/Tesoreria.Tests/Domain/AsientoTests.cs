using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Tests.Domain
{
    /// <summary>
    /// Invariantes del ledger: la factory de Asiento es el único camino de alta
    /// y no deja persistir un asiento desbalanceado, de una sola línea o con
    /// importes inválidos. Una corrección se hace con contra-asiento, nunca
    /// editando el original.
    /// </summary>
    public class AsientoTests
    {
        private static readonly DateTime Fecha = new(2026, 12, 10, 10, 0, 0);

        private static Asiento Crear(params LineaAsiento[] lineas)
            => Asiento.Crear("Venta mostrador", OrigenAsiento.PagoAprobado, Fecha, lineas);

        [Fact]
        public void Crear_Balanceado_ArmaElAsientoConTotales()
        {
            var asiento = Asiento.Crear(
                "  Venta mostrador  ",
                OrigenAsiento.PagoAprobado,
                Fecha,
                new[] { LineaAsiento.AlDebe(1, 1500m), LineaAsiento.AlHaber(2, 1500m) },
                eventoId: Guid.NewGuid(),
                referenciaExterna: "tx-1",
                creadoPor: "operador");

            Assert.Equal("Venta mostrador", asiento.Descripcion);
            Assert.Equal(OrigenAsiento.PagoAprobado, asiento.Origen);
            Assert.Equal(Fecha, asiento.Fecha);
            Assert.Equal("tx-1", asiento.ReferenciaExterna);
            Assert.Equal("operador", asiento.CreadoPor);
            Assert.Equal(1500m, asiento.Lineas.Sum(l => l.Debe));
            Assert.Equal(1500m, asiento.Lineas.Sum(l => l.Haber));
        }

        [Fact]
        public void Crear_UnaSolaLinea_Lanza()
        {
            Assert.Throws<AsientoInvalidoException>(() => Crear(LineaAsiento.AlDebe(1, 100m)));
        }

        [Fact]
        public void Crear_Desbalanceado_Lanza()
        {
            var ex = Assert.Throws<AsientoInvalidoException>(() =>
                Crear(LineaAsiento.AlDebe(1, 100m), LineaAsiento.AlHaber(2, 90m)));

            Assert.Contains("no está balanceado", ex.Message);
        }

        [Fact]
        public void Crear_LineaConDebeYHaber_Lanza()
        {
            var mixta = new LineaAsiento { CuentaId = 1, Debe = 100m, Haber = 100m };

            Assert.Throws<AsientoInvalidoException>(() =>
                Crear(mixta, LineaAsiento.AlHaber(2, 100m)));
        }

        [Fact]
        public void Crear_ImporteNegativo_Lanza()
        {
            var negativa = new LineaAsiento { CuentaId = 1, Debe = -100m };
            var valida = new LineaAsiento { CuentaId = 2, Debe = 100m };

            Assert.Throws<AsientoInvalidoException>(() => Crear(negativa, valida));
        }

        [Fact]
        public void Crear_LineaEnCero_Lanza()
        {
            var cero = new LineaAsiento { CuentaId = 1 };
            var otra = new LineaAsiento { CuentaId = 2 };

            Assert.Throws<AsientoInvalidoException>(() => Crear(cero, otra));
        }

        [Fact]
        public void Crear_DescripcionVacia_Lanza()
        {
            Assert.Throws<AsientoInvalidoException>(() =>
                Asiento.Crear("   ", OrigenAsiento.Ajuste, Fecha,
                    new[] { LineaAsiento.AlDebe(1, 1m), LineaAsiento.AlHaber(2, 1m) }));
        }

        [Fact]
        public void LineaAsiento_RedondeaADosDecimales()
        {
            var linea = LineaAsiento.AlDebe(1, 10.006m);

            Assert.Equal(10.01m, linea.Debe);
            Assert.Equal(0m, linea.Haber);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void LineaAsiento_ImporteNoPositivo_Lanza(decimal monto)
        {
            Assert.Throws<AsientoInvalidoException>(() => LineaAsiento.AlDebe(1, monto));
        }

        [Fact]
        public void LineaAsiento_SinCuenta_Lanza()
        {
            Assert.Throws<AsientoInvalidoException>(() => LineaAsiento.AlHaber(0, 10m));
        }
    }
}
