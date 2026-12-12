using Tesoreria.Application.Contabilidad;
using Tesoreria.Application.Eventos;
using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Tests.Application
{
    /// <summary>
    /// Contabilizador puro: traduce eventos a asientos y valida que el payload
    /// cierre (monto = venta + envío) antes de tocar la base. El reembolso es un
    /// contra-asiento con el desglose del pago original, no un asiento nuevo con
    /// los datos del evento.
    /// </summary>
    public class ContabilizadorDeEventosTests
    {
        private static readonly DateTime Fecha = new(2026, 12, 10, 15, 0, 0);

        private static readonly Dictionary<string, int> Cuentas = new(StringComparer.Ordinal)
        {
            [CodigosCuenta.Caja] = 1,
            [CodigosCuenta.Banco] = 2,
            [CodigosCuenta.MercadoPagoACobrar] = 3,
            [CodigosCuenta.ReembolsosAPagar] = 4,
            [CodigosCuenta.Ventas] = 5,
            [CodigosCuenta.Envios] = 6,
            [CodigosCuenta.ComisionesMercadoPago] = 7,
            [CodigosCuenta.DiferenciasDeConciliacion] = 8
        };

        private static PagoAprobadoEvento Pago(
            string metodo = "MercadoPago",
            decimal subtotal = 1400m,
            decimal costoEnvio = 100m,
            int pedidoId = 10)
            => new(pedidoId, metodo, subtotal + costoEnvio, subtotal, costoEnvio, Fecha, "tx-1");

        private static PagoRegistrado PagoRegistrado(
            string metodo = "MercadoPago",
            decimal subtotal = 1400m,
            decimal costoEnvio = 100m,
            int pedidoId = 10)
            => new()
            {
                PedidoId = pedidoId,
                MetodoPago = metodo,
                Monto = subtotal + costoEnvio,
                Subtotal = subtotal,
                CostoEnvio = costoEnvio,
                Fecha = Fecha,
                Estado = EstadoPagoRegistrado.Aprobado
            };

        private static PagoReembolsadoEvento Reembolso(
            string metodo = "MercadoPago",
            decimal monto = 1500m,
            string motivo = "cancelacion",
            int pedidoId = 10)
            => new(pedidoId, metodo, monto, Fecha.AddHours(1), motivo);

        private static LineaAsiento Linea(Asiento asiento, string codigo)
            => Assert.Single(asiento.Lineas, l => l.CuentaId == Cuentas[codigo]);

        [Theory]
        [InlineData("MercadoPago", CodigosCuenta.MercadoPagoACobrar)]
        [InlineData("Transferencia", CodigosCuenta.Banco)]
        [InlineData("Efectivo", CodigosCuenta.Caja)]
        public void PagoAprobado_DebeLaCuentaDeCobroDelMetodo(string metodo, string codigoCuenta)
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(Pago(metodo), Cuentas);

            var cobro = Linea(asiento, codigoCuenta);
            Assert.Equal(1500m, cobro.Debe);
            Assert.Equal(0m, cobro.Haber);
        }

        [Fact]
        public void PagoAprobado_SeparaVentaDeEnvioEnElHaber()
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(Pago(), Cuentas);

            Assert.Equal(3, asiento.Lineas.Count);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Haber);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Haber);
            Assert.Equal(OrigenAsiento.PagoAprobado, asiento.Origen);
            Assert.Equal("tx-1", asiento.ReferenciaExterna);
        }

        [Fact]
        public void PagoAprobado_SinEnvio_NoGeneraLineaDeEnvios()
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(Pago(costoEnvio: 0m), Cuentas);

            Assert.Equal(2, asiento.Lineas.Count);
            Assert.DoesNotContain(asiento.Lineas, l => l.CuentaId == Cuentas[CodigosCuenta.Envios]);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Haber);
        }

        [Fact]
        public void PagoAprobado_RedondeaElDesgloseADosDecimales()
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(
                new PagoAprobadoEvento(10, "MercadoPago", 100.004m, 50.004m, 50.00m, Fecha, null),
                Cuentas);

            Assert.Equal(100m, Linea(asiento, CodigosCuenta.MercadoPagoACobrar).Debe);
            Assert.Equal(50m, Linea(asiento, CodigosCuenta.Ventas).Haber);
            Assert.Equal(50m, Linea(asiento, CodigosCuenta.Envios).Haber);
        }

        [Fact]
        public void PagoAprobado_MontoQueNoCierraConElDesglose_Lanza()
        {
            var evento = new PagoAprobadoEvento(10, "MercadoPago", 1500m, 1400m, 50m, Fecha, "tx-1");

            var ex = Assert.Throws<EventoInvalidoException>(
                () => ContabilizadorDeEventos.PagoAprobado(evento, Cuentas));

            Assert.Contains("no coincide", ex.Message);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-100)]
        public void PagoAprobado_MontoNoPositivo_Lanza(decimal monto)
        {
            var evento = new PagoAprobadoEvento(10, "MercadoPago", monto, monto, 0m, Fecha, null);

            Assert.Throws<EventoInvalidoException>(
                () => ContabilizadorDeEventos.PagoAprobado(evento, Cuentas));
        }

        [Fact]
        public void PagoAprobado_DesgloseNegativo_Lanza()
        {
            var evento = new PagoAprobadoEvento(10, "MercadoPago", 1000m, 1100m, -100m, Fecha, null);

            Assert.Throws<EventoInvalidoException>(
                () => ContabilizadorDeEventos.PagoAprobado(evento, Cuentas));
        }

        [Fact]
        public void PagoAprobado_MetodoDesconocido_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(
                () => ContabilizadorDeEventos.PagoAprobado(Pago("Cripto"), Cuentas));
        }

        [Fact]
        public void PagoAprobado_PedidoInvalido_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(
                () => ContabilizadorDeEventos.PagoAprobado(Pago(pedidoId: 0), Cuentas));
        }

        [Theory]
        [InlineData("cancelacion")]
        [InlineData("devolucion_mp")]
        public void PagoReembolsado_RevierteLasLineasDelCobro(string motivo)
        {
            var pago = PagoRegistrado();

            var asiento = ContabilizadorDeEventos.PagoReembolsado(Reembolso(motivo: motivo), pago, Cuentas);

            Assert.Equal(OrigenAsiento.PagoReembolsado, asiento.Origen);
            Assert.Equal(3, asiento.Lineas.Count);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Debe);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Debe);
            Assert.Equal(1500m, Linea(asiento, CodigosCuenta.MercadoPagoACobrar).Haber);
        }

        [Fact]
        public void PagoReembolsado_SinEnvio_NoGeneraLineaDeEnvios()
        {
            var asiento = ContabilizadorDeEventos.PagoReembolsado(
                Reembolso(monto: 1400m), PagoRegistrado(costoEnvio: 0m), Cuentas);

            Assert.Equal(2, asiento.Lineas.Count);
            Assert.DoesNotContain(asiento.Lineas, l => l.CuentaId == Cuentas[CodigosCuenta.Envios]);
        }

        [Fact]
        public void PagoReembolsado_MetodoDistintoAlPago_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(Reembolso(metodo: "Transferencia"), PagoRegistrado(), Cuentas));

            Assert.Contains("no coincide con el pago", ex.Message);
        }

        [Fact]
        public void PagoReembolsado_MontoDistintoAlPago_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(Reembolso(monto: 1499m), PagoRegistrado(), Cuentas));
        }

        [Fact]
        public void PagoReembolsado_PedidoDistinto_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(Reembolso(pedidoId: 11), PagoRegistrado(), Cuentas));
        }

        [Fact]
        public void PagoReembolsado_MotivoDesconocido_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(Reembolso(motivo: "porque si"), PagoRegistrado(), Cuentas));
        }

        [Fact]
        public void PlanSinCuenta_LanzaInvalidOperation()
        {
            var incompleto = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [CodigosCuenta.Ventas] = 5,
                [CodigosCuenta.Envios] = 6
            };

            Assert.Throws<InvalidOperationException>(
                () => ContabilizadorDeEventos.PagoAprobado(Pago(), incompleto));
        }
    }
}
