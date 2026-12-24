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
        public const string TarjetaRegaloEmitida = "tarjeta-regalo.emitida";
        public const string TarjetaRegaloAnulada = "tarjeta-regalo.anulada";

        public const string MotivoCancelacion = "cancelacion";
        public const string MotivoDevolucionMp = "devolucion_mp";

        /// <summary>Método ficticio de la emisión manual/cortesía (no entró plata).</summary>
        public const string MetodoCortesia = "Cortesia";
    }

    /// <summary>
    /// Pago que entró a la tienda. <paramref name="Monto"/> es el total cobrado
    /// (subtotal + envío): el ledger separa la venta del envío con las dos partes.
    /// <paramref name="MontoConTarjetaRegalo"/> es la parte cubierta por una gift
    /// card (0 en el flujo sin canje): esa parte no cobra caja, mueve el pasivo.
    /// </summary>
    public record PagoAprobadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        decimal Subtotal,
        decimal CostoEnvio,
        DateTime Fecha,
        string? TransaccionPagoId,
        decimal MontoConTarjetaRegalo = 0);

    /// <summary>
    /// Plata que vuelve al cliente. El monto es siempre el total del pedido y el
    /// motivo distingue una cancelación del negocio de un reembolso de MercadoPago.
    /// La parte cubierta por gift card vuelve a saldo, no sale por la pasarela.
    /// </summary>
    public record PagoReembolsadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        DateTime Fecha,
        string Motivo,
        decimal MontoConTarjetaRegalo = 0);

    /// <summary>
    /// Emisión de una tarjeta de regalo (compra online o cortesía del admin).
    /// La compra con varias tarjetas encola un solo evento con el total.
    /// </summary>
    public record TarjetaRegaloEmitidaEvento(
        int? CompraTarjetaRegaloId,
        int? TarjetaRegaloId,
        decimal Monto,
        string MetodoPago,
        DateTime Fecha,
        bool Cortesia);

    /// <summary>
    /// Anulación de una tarjeta nunca usada (saldo completo) o ya agotada. Si
    /// tenía saldo, la empresa queda debiendo esa devolución: el asiento mueve
    /// el pasivo de gift cards contra Reembolsos a pagar.
    /// </summary>
    public record TarjetaRegaloAnuladaEvento(
        int TarjetaRegaloId,
        decimal Monto,
        DateTime Fecha);
}
