using System.Text.Json;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Outbox
{
    /// <summary>
    /// Punto único de encolado de eventos hacia Tesorería. Los services de dinero
    /// lo llaman antes de su SaveChanges, dentro de la misma transacción: si el
    /// cambio se revierte, el evento nunca existió; si se confirma, el evento
    /// queda garantizado para el publicador.
    /// </summary>
    public static class OutboxDeEventos
    {
        private static readonly JsonSerializerOptions OpcionesJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public static void EncolarPagoAprobado(TiendaContext context, Pedido pedido, decimal subtotal, decimal total)
            => Encolar(context, EventosTesoreria.PagoAprobado, new PagoAprobadoEvento(
                pedido.PedidoId,
                pedido.MetodoPago.ToString(),
                total,
                subtotal,
                pedido.CostoEnvio,
                DateTime.Now,
                pedido.TransaccionPagoId,
                pedido.MontoConTarjetaRegalo));

        public static void EncolarPagoReembolsado(TiendaContext context, Pedido pedido, decimal total, string motivo)
            => Encolar(context, EventosTesoreria.PagoReembolsado, new PagoReembolsadoEvento(
                pedido.PedidoId,
                pedido.MetodoPago.ToString(),
                total,
                DateTime.Now,
                motivo,
                pedido.MontoConTarjetaRegalo));

        /// <summary>
        /// Emisión de gift card. La compra con varias tarjetas encola un evento
        /// por compra (total) y la emisión manual uno por tarjeta.
        /// </summary>
        public static void EncolarTarjetaRegaloEmitida(
            TiendaContext context,
            int? compraTarjetaRegaloId,
            int? tarjetaRegaloId,
            decimal monto,
            string metodoPago,
            bool cortesia)
            => Encolar(context, EventosTesoreria.TarjetaRegaloEmitida, new TarjetaRegaloEmitidaEvento(
                compraTarjetaRegaloId,
                tarjetaRegaloId,
                monto,
                metodoPago,
                DateTime.Now,
                cortesia));

        /// <summary>Anulación con saldo: el pasivo se convierte en obligación de devolución.</summary>
        public static void EncolarTarjetaRegaloAnulada(TiendaContext context, int tarjetaRegaloId, decimal monto)
            => Encolar(context, EventosTesoreria.TarjetaRegaloAnulada, new TarjetaRegaloAnuladaEvento(
                tarjetaRegaloId,
                monto,
                DateTime.Now));

        private static void Encolar(TiendaContext context, string tipo, object payload)
        {
            context.EventosOutbox.Add(new EventoOutbox
            {
                Tipo = tipo,
                Payload = JsonSerializer.Serialize(payload, OpcionesJson),
                OcurridoEn = DateTime.Now
            });
        }
    }
}
