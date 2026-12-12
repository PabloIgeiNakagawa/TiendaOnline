namespace TiendaOnline.Application.Outbox
{
    /// <summary>
    /// Contrato de eventos que la tienda publica hacia Tesorería. Los nombres
    /// viajan como texto en el sobre y son la llave de ruteo del consumidor.
    /// </summary>
    public static class EventosTesoreria
    {
        public const string PagoAprobado = "pago.aprobado";
        public const string PagoReembolsado = "pago.reembolsado";

        public const string MotivoCancelacion = "cancelacion";
        public const string MotivoDevolucionMp = "devolucion_mp";
    }

    /// <summary>
    /// Pago que entró a la tienda. <paramref name="Monto"/> es el total cobrado
    /// (subtotal + envío): el ledger separa la venta del envío con las dos partes.
    /// </summary>
    public record PagoAprobadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        decimal Subtotal,
        decimal CostoEnvio,
        DateTime Fecha,
        string? TransaccionPagoId);

    /// <summary>
    /// Plata que vuelve al cliente. El monto es siempre el total del pedido y el
    /// motivo distingue una cancelación del negocio de un reembolso de MercadoPago.
    /// </summary>
    public record PagoReembolsadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        DateTime Fecha,
        string Motivo);
}
