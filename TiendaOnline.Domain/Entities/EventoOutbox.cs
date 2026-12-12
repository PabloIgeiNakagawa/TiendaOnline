namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Evento de negocio pendiente de publicar hacia Tesorería (patrón outbox).
    /// Se escribe en la misma transacción que el cambio que lo origina, así el
    /// evento no puede perderse ni duplicarse respecto del cambio de dinero; el
    /// job publicador lo despacha después y la idempotencia del consumidor queda
    /// anclada al EventoId.
    /// </summary>
    public class EventoOutbox
    {
        public const int LargoMaximoTipo = 50;
        public const int LargoMaximoError = 1000;

        public int EventoOutboxId { get; set; }

        /// <summary>
        /// Clave idempotente del evento: el consumidor la usa para no aplicar dos
        /// veces el mismo asiento si un reintento llegó después de un ACK perdido.
        /// </summary>
        public Guid EventoId { get; set; } = Guid.NewGuid();

        public string Tipo { get; set; } = string.Empty;

        /// <summary>JSON del evento con los datos de negocio (montos, pedido, método).</summary>
        public string Payload { get; set; } = string.Empty;

        public DateTime OcurridoEn { get; set; } = DateTime.Now;

        /// <summary>Null mientras está pendiente; se completa cuando Tesorería acusa recibo.</summary>
        public DateTime? PublicadoEn { get; set; }

        public int Intentos { get; set; }

        /// <summary>Último error de publicación, para diagnóstico desde la base.</summary>
        public string? UltimoError { get; set; }
    }
}
