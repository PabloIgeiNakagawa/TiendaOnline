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
        public static readonly IReadOnlySet<string> MetodosDePagoValidos = new HashSet<string>(StringComparer.Ordinal)
        {
            "MercadoPago",
            "Transferencia",
            "Efectivo"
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

            if (monto <= 0)
                throw new EventoInvalidoException("El monto del pago debe ser mayor a cero.");

            if (subtotal < 0 || costoEnvio < 0)
                throw new EventoInvalidoException("El desglose del pago no puede ser negativo.");

            if (monto != subtotal + costoEnvio)
                throw new EventoInvalidoException(
                    $"El monto ({monto}) no coincide con el desglose ({subtotal} + {costoEnvio}).");

            var lineas = new List<LineaAsiento>
            {
                LineaAsiento.AlDebe(Cuenta(cuentas, CuentaDeCobro(evento.MetodoPago)), monto)
            };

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
        /// (Ventas y Envíos al Debe, la cuenta de cobro al Haber). No se edita el
        /// asiento del pago: la historia queda completa.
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

            if (decimal.Round(evento.Monto, 2) != decimal.Round(pago.Monto, 2))
                throw new EventoInvalidoException(
                    $"El monto del reembolso ({evento.Monto}) no coincide con el pago ({pago.Monto}).");

            if (!MotivosDeReembolsoValidos.Contains(evento.Motivo))
                throw new EventoInvalidoException($"Motivo de reembolso desconocido: '{evento.Motivo}'.");

            var lineas = new List<LineaAsiento>();

            if (pago.Subtotal > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.Ventas), pago.Subtotal));

            if (pago.CostoEnvio > 0)
                lineas.Add(LineaAsiento.AlDebe(Cuenta(cuentas, CodigosCuenta.Envios), pago.CostoEnvio));

            lineas.Add(LineaAsiento.AlHaber(Cuenta(cuentas, CuentaDeCobro(pago.MetodoPago)), pago.Monto));

            return Asiento.Crear(
                $"Reembolso del pedido #{pago.PedidoId} ({pago.MetodoPago})",
                OrigenAsiento.PagoReembolsado,
                evento.Fecha,
                lineas);
        }

        /// <summary>
        /// Cuenta de activo que recibe el dinero según el método: MP queda a
        /// cobrar hasta la liquidación, la transferencia entra al banco y el
        /// efectivo a la caja.
        /// </summary>
        public static string CuentaDeCobro(string metodoPago) => metodoPago switch
        {
            "MercadoPago" => CodigosCuenta.MercadoPagoACobrar,
            "Transferencia" => CodigosCuenta.Banco,
            "Efectivo" => CodigosCuenta.Caja,
            _ => throw new EventoInvalidoException($"Método de pago desconocido: '{metodoPago}'.")
        };

        private static int Cuenta(IReadOnlyDictionary<string, int> cuentas, string codigo)
            => cuentas.TryGetValue(codigo, out var id)
                ? id
                : throw new InvalidOperationException($"El plan de cuentas no tiene la cuenta '{codigo}'.");
    }
}
