using System.Text.Json;

namespace Tesoreria.Application.Eventos
{
    /// <summary>
    /// Contrato de eventos publicado por la tienda. Los nombres son la llave de
    /// ruteo; un tipo desconocido se rechaza sin tocar el ledger. El espejo del
    /// contrato en la tienda vive en TiendaOnline.Application/Outbox.
    /// </summary>
    public static class TiposEventoTesoreria
    {
        public const string PagoAprobado = "pago.aprobado";
        public const string PagoReembolsado = "pago.reembolsado";
        public const string TarjetaRegaloEmitida = "tarjeta-regalo.emitida";
        public const string TarjetaRegaloAnulada = "tarjeta-regalo.anulada";
    }

    /// <summary>Sobre que recibe el endpoint de ingesta (el payload va embebido).</summary>
    public record EventoEntranteDto(
        Guid EventoId,
        string Tipo,
        DateTime OcurridoEn,
        JsonElement Payload);

    /// <summary>Pago que entró: total cobrado con su desglose de venta y envío.</summary>
    public record PagoAprobadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        decimal Subtotal,
        decimal CostoEnvio,
        DateTime Fecha,
        string? TransaccionPagoId,
        decimal MontoConTarjetaRegalo = 0);

    /// <summary>Plata que vuelve al cliente, total del pedido y motivo.</summary>
    public record PagoReembolsadoEvento(
        int PedidoId,
        string MetodoPago,
        decimal Monto,
        DateTime Fecha,
        string Motivo,
        decimal MontoConTarjetaRegalo = 0);

    /// <summary>
    /// Emisión de una o varias tarjetas de regalo: compra online (identificada
    /// por la compra y con el total) o emisión manual de cortesía (identificada
    /// por la tarjeta). El dinero entra como pasivo por canjear.
    /// </summary>
    public record TarjetaRegaloEmitidaEvento(
        int? CompraTarjetaRegaloId,
        int? TarjetaRegaloId,
        decimal Monto,
        string MetodoPago,
        DateTime Fecha,
        bool Cortesia);

    /// <summary>
    /// Anulación de una tarjeta cuyo saldo vuelve a deber la empresa: el pasivo
    /// de tarjetas de regalo se reclasifica a Reembolsos a pagar.
    /// </summary>
    public record TarjetaRegaloAnuladaEvento(
        int TarjetaRegaloId,
        decimal Monto,
        DateTime Fecha);
}
