using System.ComponentModel.DataAnnotations;
using Tesoreria.Domain.Exceptions;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Qué generó el asiento. El origen es dato de auditoría y de filtro, no
    /// cambia la contabilización.
    /// </summary>
    public enum OrigenAsiento
    {
        [Display(Name = "Pago aprobado")]
        PagoAprobado = 0,

        [Display(Name = "Pago reembolsado")]
        PagoReembolsado = 1,

        [Display(Name = "Ajuste manual")]
        Ajuste = 2,

        [Display(Name = "Liquidación importada")]
        Liquidacion = 3,

        [Display(Name = "Arqueo de caja")]
        Arqueo = 4,

        [Display(Name = "Emisión de tarjeta de regalo")]
        EmisionTarjetaRegalo = 5,

        [Display(Name = "Anulación de tarjeta de regalo")]
        AnulacionTarjetaRegalo = 6
    }

    /// <summary>
    /// Asiento del libro mayor. Es inmutable: se crea a través de la factory que
    /// valida el balance y no se modifica nunca. Una corrección se registra con
    /// otro asiento (contra-asiento), preservando la historia completa.
    /// </summary>
    public class Asiento
    {
        public int AsientoId { get; set; }

        public DateTime Fecha { get; set; } = DateTime.Now;

        [Required]
        [MaxLength(200)]
        public string Descripcion { get; set; } = string.Empty;

        public OrigenAsiento Origen { get; set; }

        /// <summary>Referencia externa (p. ej. transacción de MercadoPago).</summary>
        [MaxLength(100)]
        public string? ReferenciaExterna { get; set; }

        /// <summary>Evento de la tienda que originó el asiento (trazabilidad).</summary>
        public Guid? EventoId { get; set; }

        [MaxLength(100)]
        public string? CreadoPor { get; set; }

        public DateTime CreadoEn { get; set; } = DateTime.Now;

        public ICollection<LineaAsiento> Lineas { get; set; } = new List<LineaAsiento>();

        /// <summary>
        /// Factory única de asientos: acá viven las invariantes del ledger
        /// (dos o más líneas, un solo lado por línea, Debe = Haber y total > 0).
        /// Ningún camino de código puede persistir un asiento desbalanceado.
        /// </summary>
        public static Asiento Crear(
            string descripcion,
            OrigenAsiento origen,
            DateTime fecha,
            IEnumerable<LineaAsiento> lineas,
            Guid? eventoId = null,
            string? referenciaExterna = null,
            string? creadoPor = null)
        {
            if (string.IsNullOrWhiteSpace(descripcion))
                throw new AsientoInvalidoException("El asiento necesita una descripción.");

            var lista = lineas.ToList();
            if (lista.Count < 2)
                throw new AsientoInvalidoException("Un asiento necesita al menos dos líneas.");

            if (lista.Any(l => l.Debe < 0 || l.Haber < 0))
                throw new AsientoInvalidoException("Una línea no puede tener importes negativos.");

            if (lista.Any(l => (l.Debe > 0) == (l.Haber > 0)))
                throw new AsientoInvalidoException("Cada línea debe tener importe en un solo lado (Debe o Haber).");

            var totalDebe = lista.Sum(l => l.Debe);
            var totalHaber = lista.Sum(l => l.Haber);

            if (totalDebe != totalHaber)
                throw new AsientoInvalidoException($"El asiento no está balanceado: Debe {totalDebe} vs Haber {totalHaber}.");

            if (totalDebe <= 0)
                throw new AsientoInvalidoException("El asiento debe mover un importe mayor a cero.");

            return new Asiento
            {
                Descripcion = descripcion.Trim(),
                Origen = origen,
                Fecha = fecha,
                EventoId = eventoId,
                ReferenciaExterna = referenciaExterna,
                CreadoPor = creadoPor,
                CreadoEn = DateTime.Now,
                Lineas = lista
            };
        }
    }
}
