using System.ComponentModel.DataAnnotations;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Formato del CSV importado. El formato define de dónde viene la plata,
    /// no la cuenta contable: eso lo resuelve el origen del movimiento.
    /// </summary>
    public enum FormatoImportacion
    {
        [Display(Name = "Liquidación MercadoPago")]
        LiquidacionMercadoPago = 0,

        [Display(Name = "Extracto bancario")]
        ExtractoBancario = 1
    }

    /// <summary>
    /// Lote de movimientos externos importado de un CSV. El hash del archivo
    /// hace la importación idempotente: subir dos veces el mismo extracto no
    /// duplica plata ni pisa la conciliación ya hecha.
    /// </summary>
    public class ImportacionConciliacion
    {
        public int ImportacionConciliacionId { get; set; }

        /// <summary>SHA-256 hexadecimal del contenido: la identidad del archivo.</summary>
        [Required]
        [MaxLength(64)]
        public string HashArchivo { get; set; } = string.Empty;

        public FormatoImportacion Formato { get; set; }

        [Required]
        [MaxLength(200)]
        public string NombreArchivo { get; set; } = string.Empty;

        public DateTime ImportadoEn { get; set; } = DateTime.Now;

        public int FilasLeidas { get; set; }

        public int FilasImportadas { get; set; }

        /// <summary>Filas con referencia ya vista: no se duplican.</summary>
        public int FilasDuplicadas { get; set; }

        public ICollection<MovimientoExterno> Movimientos { get; set; } = new List<MovimientoExterno>();
    }
}
