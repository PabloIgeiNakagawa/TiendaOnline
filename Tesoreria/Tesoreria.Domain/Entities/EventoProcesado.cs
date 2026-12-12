using System.ComponentModel.DataAnnotations;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Recibo idempotente de un evento de la tienda. La clave es el EventoId que
    /// genera el outbox: aunque el publicador reenvíe por un ACK perdido, el
    /// segundo intento encuentra la fila y no vuelve a contabilizar. Se guarda el
    /// payload crudo para auditoría y reconstrucción.
    /// </summary>
    public class EventoProcesado
    {
        public Guid EventoId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Tipo { get; set; } = string.Empty;

        [Required]
        public string Payload { get; set; } = string.Empty;

        public DateTime OcurridoEn { get; set; }

        public DateTime RecibidoEn { get; set; } = DateTime.Now;
    }
}
