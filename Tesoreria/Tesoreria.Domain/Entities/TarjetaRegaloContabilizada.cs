namespace Tesoreria.Domain.Entities
{
    public enum TipoTarjetaRegaloContabilizada
    {
        Emitida = 0,
        Anulada = 1
    }

    /// <summary>
    /// Proyección de emisiones y anulaciones de tarjetas de regalo recibidas
    /// de la tienda. La deduplicación se hace por la identidad económica: una
    /// compra se emite una sola vez y una tarjeta se anula una sola vez.
    /// </summary>
    public class TarjetaRegaloContabilizada
    {
        public int TarjetaRegaloContabilizadaId { get; set; }

        /// <summary>Evento que la trajo (trazabilidad y reintentos del outbox).</summary>
        public Guid EventoId { get; set; }

        public TipoTarjetaRegaloContabilizada Tipo { get; set; }

        public int? CompraTarjetaRegaloId { get; set; }

        public int? TarjetaRegaloId { get; set; }

        public decimal Monto { get; set; }

        public DateTime Fecha { get; set; }

        public int AsientoId { get; set; }
        public Asiento Asiento { get; set; } = null!;
    }
}
