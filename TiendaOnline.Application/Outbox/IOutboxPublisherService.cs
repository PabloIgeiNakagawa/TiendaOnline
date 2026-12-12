namespace TiendaOnline.Application.Outbox
{
    public interface IOutboxPublisherService
    {
        /// <summary>
        /// Publica el lote de eventos pendientes hacia Tesorería. Un evento que
        /// falla queda pendiente con su error y se reintenta en la próxima corrida;
        /// los demás no se bloquean.
        /// </summary>
        Task PublicarPendientesAsync(CancellationToken ct = default);
    }
}
