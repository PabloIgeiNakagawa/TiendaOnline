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
            [CodigosCuenta.DiferenciasDeConciliacion] = 8,
            [CodigosCuenta.TarjetasRegaloPorCanjear] = 9,
            [CodigosCuenta.TarjetasRegaloCortesia] = 10
        };

        private static PagoAprobadoEvento Pago(
            string metodo = "MercadoPago",
            decimal subtotal = 1400m,
            decimal costoEnvio = 100m,
            int pedidoId = 10,
            decimal conTarjeta = 0m)
            => new(pedidoId, metodo, subtotal + costoEnvio, subtotal, costoEnvio, Fecha, "tx-1", conTarjeta);

        private static PagoRegistrado PagoRegistrado(
            string metodo = "MercadoPago",
            decimal subtotal = 1400m,
            decimal costoEnvio = 100m,
            int pedidoId = 10,
            decimal conTarjeta = 0m)
            => new()
            {
                PedidoId = pedidoId,
                MetodoPago = metodo,
                Monto = subtotal + costoEnvio,
                Subtotal = subtotal,
                CostoEnvio = costoEnvio,
                MontoConTarjetaRegalo = conTarjeta,
                Fecha = Fecha,
                Estado = EstadoPagoRegistrado.Aprobado
            };

        private static PagoReembolsadoEvento Reembolso(
            string metodo = "MercadoPago",
            decimal monto = 1500m,
            string motivo = "cancelacion",
            int pedidoId = 10,
            decimal conTarjeta = 0m)
            => new(pedidoId, metodo, monto, Fecha.AddHours(1), motivo, conTarjeta);

        private static TarjetaRegaloEmitidaEvento Emision(
            int? compraId = 7,
            int? tarjetaId = null,
            decimal monto = 25000m,
            string metodo = "Transferencia",
            bool cortesia = false)
            => new(compraId, tarjetaId, monto, metodo, Fecha, cortesia);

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
        public void PagoAprobado_ConTarjetaRegaloParcial_DebitaCobroYPasivoYAcreditaVentaYEnvio()
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(Pago(conTarjeta: 500m), Cuentas);

            Assert.Equal(4, asiento.Lineas.Count);
            Assert.Equal(1000m, Linea(asiento, CodigosCuenta.MercadoPagoACobrar).Debe);
            Assert.Equal(500m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Debe);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Haber);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Haber);
        }

        [Fact]
        public void PagoAprobado_TarjetaRegaloCubreTodo_DebitaSoloElPasivo()
        {
            var asiento = ContabilizadorDeEventos.PagoAprobado(
                Pago(metodo: "TarjetaRegalo", conTarjeta: 1500m), Cuentas);

            Assert.Equal(3, asiento.Lineas.Count);
            Assert.Equal(1500m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Debe);
            Assert.DoesNotContain(asiento.Lineas, l => l.CuentaId == Cuentas[CodigosCuenta.MercadoPagoACobrar]);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Haber);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Haber);
        }

        [Fact]
        public void PagoAprobado_MetodoTarjetaRegaloConRemanente_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoAprobado(
                    Pago(metodo: "TarjetaRegalo", conTarjeta: 500m), Cuentas));

            Assert.Contains("cubierto en su totalidad", ex.Message);
        }

        [Fact]
        public void PagoAprobado_MetodoDeCobroSinRemanente_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoAprobado(Pago(conTarjeta: 1500m), Cuentas));

            Assert.Contains("monto a cobrar", ex.Message);
        }

        [Theory]
        [InlineData(1501)]
        [InlineData(-1)]
        public void PagoAprobado_TarjetaRegaloFueraDeRango_Lanza(decimal conTarjeta)
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoAprobado(Pago(conTarjeta: conTarjeta), Cuentas));
        }

        [Fact]
        public void PagoReembolsado_ConTarjetaRegaloParcial_AcreditaCobroYPasivo()
        {
            var asiento = ContabilizadorDeEventos.PagoReembolsado(
                Reembolso(conTarjeta: 500m), PagoRegistrado(conTarjeta: 500m), Cuentas);

            Assert.Equal(4, asiento.Lineas.Count);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Debe);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Debe);
            Assert.Equal(1000m, Linea(asiento, CodigosCuenta.MercadoPagoACobrar).Haber);
            Assert.Equal(500m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Haber);
        }

        [Fact]
        public void PagoReembolsado_TarjetaRegaloCubreTodo_AcreditaSoloElPasivo()
        {
            var asiento = ContabilizadorDeEventos.PagoReembolsado(
                Reembolso(metodo: "TarjetaRegalo", conTarjeta: 1500m),
                PagoRegistrado(metodo: "TarjetaRegalo", conTarjeta: 1500m),
                Cuentas);

            Assert.Equal(3, asiento.Lineas.Count);
            Assert.Equal(1400m, Linea(asiento, CodigosCuenta.Ventas).Debe);
            Assert.Equal(100m, Linea(asiento, CodigosCuenta.Envios).Debe);
            Assert.Equal(1500m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Haber);
            Assert.DoesNotContain(asiento.Lineas, l => l.CuentaId == Cuentas[CodigosCuenta.MercadoPagoACobrar]);
        }

        [Fact]
        public void PagoReembolsado_TarjetaRegaloDelEventoNoCoincideConElPago_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(
                    Reembolso(conTarjeta: 0m), PagoRegistrado(conTarjeta: 500m), Cuentas));

            Assert.Contains("no coincide con el pago", ex.Message);
        }

        [Fact]
        public void PagoReembolsado_MetodoTarjetaRegaloConParteCobrada_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(
                    Reembolso(metodo: "TarjetaRegalo", conTarjeta: 500m),
                    PagoRegistrado(metodo: "TarjetaRegalo", conTarjeta: 500m),
                    Cuentas));

            Assert.Contains("no tiene parte cobrada", ex.Message);
        }

        [Fact]
        public void PagoReembolsado_MetodoComunCubiertoTodoConTarjeta_Lanza()
        {
            var ex = Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.PagoReembolsado(
                    Reembolso(conTarjeta: 1500m), PagoRegistrado(conTarjeta: 1500m), Cuentas));

            Assert.Contains("no tiene una parte cobrada", ex.Message);
        }

        [Theory]
        [InlineData("MercadoPago", CodigosCuenta.MercadoPagoACobrar)]
        [InlineData("Transferencia", CodigosCuenta.Banco)]
        [InlineData("Efectivo", CodigosCuenta.Caja)]
        public void TarjetaRegaloEmitida_DebitaLaCuentaDeCobroYAcreditaElPasivo(string metodo, string codigoCuenta)
        {
            var asiento = ContabilizadorDeEventos.TarjetaRegaloEmitida(Emision(metodo: metodo), Cuentas);

            Assert.Equal(OrigenAsiento.EmisionTarjetaRegalo, asiento.Origen);
            Assert.Equal(2, asiento.Lineas.Count);
            Assert.Equal(25000m, Linea(asiento, codigoCuenta).Debe);
            Assert.Equal(25000m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Haber);
            Assert.Contains("compra #7", asiento.Descripcion);
        }

        [Fact]
        public void TarjetaRegaloEmitida_DeCortesia_DebitaElGastoYAcreditaElPasivo()
        {
            var asiento = ContabilizadorDeEventos.TarjetaRegaloEmitida(
                Emision(compraId: null, tarjetaId: 12, monto: 10000m, metodo: "Cortesia", cortesia: true),
                Cuentas);

            Assert.Equal(OrigenAsiento.EmisionTarjetaRegalo, asiento.Origen);
            Assert.Equal(2, asiento.Lineas.Count);
            Assert.Equal(10000m, Linea(asiento, CodigosCuenta.TarjetasRegaloCortesia).Debe);
            Assert.Equal(10000m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Haber);
            Assert.Contains("tarjeta #12", asiento.Descripcion);
            Assert.Contains("cortesía", asiento.Descripcion);
        }

        [Fact]
        public void TarjetaRegaloEmitida_CortesiaConOtroMetodo_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloEmitida(
                    Emision(compraId: null, tarjetaId: 12, metodo: "Transferencia", cortesia: true),
                    Cuentas));
        }

        [Theory]
        [InlineData("Cortesia")]
        [InlineData("TarjetaRegalo")]
        public void TarjetaRegaloEmitida_ConCobroYMetodoInvalido_Lanza(string metodo)
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloEmitida(
                    Emision(metodo: metodo, cortesia: false),
                    Cuentas));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-100)]
        public void TarjetaRegaloEmitida_MontoNoPositivo_Lanza(decimal monto)
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloEmitida(Emision(monto: monto), Cuentas));
        }

        [Fact]
        public void TarjetaRegaloEmitida_SinCompraNiTarjeta_Lanza()
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloEmitida(
                    Emision(compraId: null, tarjetaId: null), Cuentas));
        }

        [Theory]
        [InlineData(0, null)]
        [InlineData(null, 0)]
        public void TarjetaRegaloEmitida_IdentificadorNoPositivo_Lanza(int? compraId, int? tarjetaId)
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloEmitida(
                    Emision(compraId: compraId, tarjetaId: tarjetaId), Cuentas));
        }

        [Fact]
        public void TarjetaRegaloAnulada_ReclasificaElPasivoAReembolsosAPagar()
        {
            var asiento = ContabilizadorDeEventos.TarjetaRegaloAnulada(
                new TarjetaRegaloAnuladaEvento(12, 10000m, Fecha), Cuentas);

            Assert.Equal(OrigenAsiento.AnulacionTarjetaRegalo, asiento.Origen);
            Assert.Equal(2, asiento.Lineas.Count);
            Assert.Equal(10000m, Linea(asiento, CodigosCuenta.TarjetasRegaloPorCanjear).Debe);
            Assert.Equal(10000m, Linea(asiento, CodigosCuenta.ReembolsosAPagar).Haber);
        }

        [Theory]
        [InlineData(0, 10000)]
        [InlineData(12, 0)]
        [InlineData(12, -100)]
        public void TarjetaRegaloAnulada_DatosInvalidos_Lanza(int tarjetaId, decimal monto)
        {
            Assert.Throws<EventoInvalidoException>(() =>
                ContabilizadorDeEventos.TarjetaRegaloAnulada(
                    new TarjetaRegaloAnuladaEvento(tarjetaId, monto, Fecha), Cuentas));
        }

        [Theory]
        [InlineData("TarjetaRegalo")]
        [InlineData("Cortesia")]
        public void CuentaDeCobro_MetodoSinCobro_Lanza(string metodo)
        {
            Assert.Throws<EventoInvalidoException>(() => ContabilizadorDeEventos.CuentaDeCobro(metodo));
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
