using Tesoreria.Application.Eventos;
using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Application.Contabilidad
{
    /// <summary>
    /// Traduce eventos de dinero a asientos. Es lógica pura (sin EF ni HTTP):
    /// recibe el plan de cuentas ya resuelto y devuelve el asiento listo para
    /// persistir. Las validaciones de coherencia del payload viven acá para que
    /// un evento manipulado no llegue a la base.
    /// </summary>
    public static class ContabilizadorDeEventos
    {
        public const string MetodoTarjetaRegalo = "TarjetaRegalo";
        public const string MetodoCortesia = "Cortesia";

        public static readonly IReadOnlySet<string> MetodosDePagoValidos = new HashSet<string>(StringComparer.Ordinal)
        {
            "MercadoPago",
            "Transferencia",
            "Efectivo",
            MetodoTarjetaRegalo
        };

        public static readonly IReadOnlySet<string> MotivosDeReembolsoValidos = new HashSet<string>(StringComparer.Ordinal)
        {
            "cancelacion",
            "devolucion_mp"
        };

        public static Asiento PagoAprobado(PagoAprobadoEvento evento, IReadOnlyDictionary<string, int> cuentas)
        {
            if (evento.PedidoId <= 0)
                throw new EventoInvalidoException("El evento no trae un pedido válido.");

            if (!MetodosDePagoValidos.Contains(evento.MetodoPago))
                throw new EventoInvalidoException($"Método de pago desconocido: '{evento.MetodoPago}'.");

            var monto = decimal.Round(evento.Monto, 2);
            var subtotal = decimal.Round(evento.Subtotal, 2);
            var costoEnvio = decimal.Round(evento.CostoEnvio, 2);
            var conTarjeta = decimal.Round(evento.MontoConTarjetaRegalo, 2);

            if (monto <= 0)
                throw new EventoInvalidoException("El monto del pago debe ser mayor a cero.");

            if (subtotal < 0 || costoEnvio < 0)
                throw new EventoInvalidoException("El desglose del pago no puede ser negativo.");

            if (conTarjeta < 0)
                throw new EventoInvalidoException("La parte con tarjeta de regalo no puede ser negativa.");

            if (conTarjeta > monto)
                throw new EventoInvalidoException("La parte con tarjeta de regalo no puede superar el monto del pago.");

            if (monto != subtotal + costoEnvio)
                throw new EventoInvalidoException(
                    $"El monto ({monto}) no coincide con el desglose ({subtotal} + {costoEnvio}).");

            var cobro = monto - conTarjeta;
            if (evento.MetodoPago == MetodoTarjetaRegalo)
            {
                if (cobro != 0)
                    throw new EventoInvalidoException(
                        "Un pago con tarjeta de regalo como método debe estar cubierto en su totalidad.");
            }
            else if (cobro <= 0)
            {
                throw new EventoInvalidoException(
                    "El pago necesita un monto a cobrar por el método cuando no se cubre todo con tarjeta de regalo.");
            }

            var lineas = new List<LineaAsiento>();

            if (cobro > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CuentaDeCobro(evento.MetodoPago)), cobro));

            if (conTarjeta > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.TarjetasRegaloPorCanjear), conTarjeta));

            if (subtotal > 0)
                lineas.Add(LineaAsiento.AlHaber(Cuenta(cuentas, CodigosCuenta.Ventas), subtotal));

            if (costoEnvio > 0)
                lineas.Add(LineaAsiento.AlHaber(Cuenta(cuentas, CodigosCuenta.Envios), costoEnvio));

            return Asiento.Crear(
                $"Pago aprobado del pedido #{evento.PedidoId} ({evento.MetodoPago})",
                OrigenAsiento.PagoAprobado,
                evento.Fecha,
                lineas,
                referenciaExterna: evento.TransaccionPagoId);
        }

        /// <summary>
        /// Contra-asiento del cobro: revierte exactamente las líneas originales
        /// (Ventas y Envíos al Debe, la cuenta de cobro y la parte con tarjeta
        /// de regalo al Haber). No se edita el asiento del pago: la historia
        /// queda completa.
        /// </summary>
        public static Asiento PagoReembolsado(
            PagoReembolsadoEvento evento,
            PagoRegistrado pago,
            IReadOnlyDictionary<string, int> cuentas)
        {
            if (evento.PedidoId != pago.PedidoId)
                throw new EventoInvalidoException("El reembolso no corresponde al pedido del pago registrado.");

            if (!string.Equals(evento.MetodoPago, pago.MetodoPago, StringComparison.Ordinal))
                throw new EventoInvalidoException(
                    $"El método del reembolso ('{evento.MetodoPago}') no coincide con el pago ('{pago.MetodoPago}').");

            var montoPago = decimal.Round(pago.Monto, 2);

            if (decimal.Round(evento.Monto, 2) != montoPago)
                throw new EventoInvalidoException(
                    $"El monto del reembolso ({evento.Monto}) no coincide con el pago ({pago.Monto}).");

            var conTarjetaPago = decimal.Round(pago.MontoConTarjetaRegalo, 2);
            var conTarjetaEvento = decimal.Round(evento.MontoConTarjetaRegalo, 2);

            if (conTarjetaEvento != conTarjetaPago)
                throw new EventoInvalidoException(
                    $"La parte con tarjeta de regalo del reembolso ({conTarjetaEvento}) no coincide con el pago ({conTarjetaPago}).");

            if (conTarjetaPago < 0 || conTarjetaPago > montoPago)
                throw new EventoInvalidoException(
                    "La parte con tarjeta de regalo del pago no es coherente con su monto.");

            if (!MotivosDeReembolsoValidos.Contains(evento.Motivo))
                throw new EventoInvalidoException($"Motivo de reembolso desconocido: '{evento.Motivo}'.");

            var parteCobro = montoPago - conTarjetaPago;
            if (pago.MetodoPago == MetodoTarjetaRegalo)
            {
                if (parteCobro != 0)
                    throw new EventoInvalidoException(
                        "Un pago con tarjeta de regalo como método no tiene parte cobrada por otra vía.");
            }
            else if (parteCobro <= 0)
            {
                throw new EventoInvalidoException(
                    "El pago no tiene una parte cobrada por un método distinto a tarjeta de regalo.");
            }

            var lineas = new List<LineaAsiento>();

            if (pago.Subtotal > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.Ventas), pago.Subtotal));

            if (pago.CostoEnvio > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.Envios), pago.CostoEnvio));

            if (parteCobro > 0)
                lineas.Add(LineaAsiento.AlHaber(Cuenta(cuentas, CuentaDeCobro(pago.MetodoPago)), parteCobro));

            if (conTarjetaPago > 0)
                lineas.Add(LineaAsiento.AlHaber(Cuenta(cuentas, CodigosCuenta.TarjetasRegaloPorCanjear), conTarjetaPago));

            return Asiento.Crear(
                $"Reembolso del pedido #{pago.PedidoId} ({pago.MetodoPago})",
                OrigenAsiento.PagoReembolsado,
                evento.Fecha,
                lineas);
        }

        /// <summary>
        /// Emisión de tarjetas de regalo: con cobro debita la cuenta del medio
        /// de pago; de cortesía debita el gasto de cortesías. En ambos casos
        /// acredita el pasivo que se reconoce como venta recién al canjear.
        /// </summary>
        public static Asiento TarjetaRegaloEmitida(
            TarjetaRegaloEmitidaEvento evento,
            IReadOnlyDictionary<string, int> cuentas)
        {
            if (evento.CompraTarjetaRegaloId is <= 0 || evento.TarjetaRegaloId is <= 0)
                throw new EventoInvalidoException("La emisión no trae una compra o tarjeta de regalo válida.");

            if (!evento.CompraTarjetaRegaloId.HasValue && !evento.TarjetaRegaloId.HasValue)
                throw new EventoInvalidoException("La emisión no trae una compra ni una tarjeta de regalo.");

            var monto = decimal.Round(evento.Monto, 2);
            if (monto <= 0)
                throw new EventoInvalidoException("El monto de la tarjeta de regalo debe ser mayor a cero.");

            string cuentaDebe;
            if (evento.Cortesia)
            {
                if (!string.Equals(evento.MetodoPago, MetodoCortesia, StringComparison.Ordinal))
                    throw new EventoInvalidoException(
                        $"La emisión de cortesía debe venir con método '{MetodoCortesia}'.");

                cuentaDebe = CodigosCuenta.TarjetasRegaloCortesia;
            }
            else
            {
                if (string.Equals(evento.MetodoPago, MetodoCortesia, StringComparison.Ordinal))
                    throw new EventoInvalidoException("Una emisión con cobro no puede venir como cortesía.");

                if (!MetodosDePagoValidos.Contains(evento.MetodoPago) || evento.MetodoPago == MetodoTarjetaRegalo)
                    throw new EventoInvalidoException(
                        $"Método de pago inválido para emitir una tarjeta de regalo: '{evento.MetodoPago}'.");

                cuentaDebe = CuentaDeCobro(evento.MetodoPago);
            }

            var lineas = new List<LineaAsiento>
            {
                LineaAsiento.AlDebe(Cuenta(cuentas, cuentaDebe), monto),
                LineaAsiento.AlHaber(Cuenta(cuentas, CodigosCuenta.TarjetasRegaloPorCanjear), monto)
            };

            var referencia = evento.CompraTarjetaRegaloId.HasValue
                ? $"compra #{evento.CompraTarjetaRegaloId}"
                : $"tarjeta #{evento.TarjetaRegaloId}";

            var condicion = evento.Cortesia ? ", cortesía" : $" ({evento.MetodoPago})";

            return Asiento.Crear(
                $"Emisión de tarjeta de regalo ({referencia}){condicion}",
                OrigenAsiento.EmisionTarjetaRegalo,
                evento.Fecha,
                lineas);
        }

        /// <summary>
        /// Anulación de una tarjeta con saldo: el pasivo pendiente de canjear se
        /// reclasifica a Reembolsos a pagar (la empresa deberá devolver el dinero).
        /// </summary>
        public static Asiento TarjetaRegaloAnulada(
            TarjetaRegaloAnuladaEvento evento,
            IReadOnlyDictionary<string, int> cuentas)
        {
            if (evento.TarjetaRegaloId <= 0)
                throw new EventoInvalidoException("La anulación no trae una tarjeta de regalo válida.");

            var monto = decimal.Round(evento.Monto, 2);
            if (monto <= 0)
                throw new EventoInvalidoException("El monto de la anulación debe ser mayor a cero.");

            var lineas = new List<LineaAsiento>
            {
                LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.TarjetasRegaloPorCanjear), monto),
                LineaAsiento.AlHaber(Cuenta(cuentas, CodigosCuenta.ReembolsosAPagar), monto)
            };

            return Asiento.Crear(
                $"Anulación de tarjeta de regalo #{evento.TarjetaRegaloId}",
                OrigenAsiento.AnulacionTarjetaRegalo,
                evento.Fecha,
                lineas);
        }

        /// <summary>
        /// Cuenta de activo que recibe el dinero según el método: MP queda a
        /// cobrar hasta la liquidación, la transferencia entra al banco y el
        /// efectivo a la caja. La tarjeta de regalo no cobra: debita el pasivo
        /// y se trata aparte en cada asiento.
        /// </summary>
        public static string CuentaDeCobro(string metodoPago) => metodoPago switch
        {
            "MercadoPago" => CodigosCuenta.MercadoPagoACobrar,
            "Transferencia" => CodigosCuenta.Banco,
            "Efectivo" => CodigosCuenta.Caja,
            MetodoTarjetaRegalo => throw new EventoInvalidoException(
                "La tarjeta de regalo no tiene cuenta de cobro: debita el pasivo."),
            _ => throw new EventoInvalidoException($"Método de pago desconocido: '{metodoPago}'.")
        };

        private static int Cuenta(IReadOnlyDictionary<string, int> cuentas, string codigo)
            => cuentas.TryGetValue(codigo, out var id)
                ? id
                : throw new InvalidOperationException($"El plan de cuentas no tiene la cuenta '{codigo}'.");
    }
}
