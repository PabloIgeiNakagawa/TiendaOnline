using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    public enum TipoMovimientoTarjetaRegalo
    {
        [Display(Name = "Emisión")]
        Emision = 0,

        [Display(Name = "Canje")]
        Canje = 1,

        [Display(Name = "Reversión")]
        Reversion = 2,

        [Display(Name = "Anulación")]
        Anulacion = 3
    }

    /// <summary>
    /// Historial de saldo de una tarjeta de regalo. El monto siempre es positivo:
    /// el tipo de movimiento define si suma (emisión/reversión) o resta
    /// (canje/anulación). Es la evidencia de cada débito y crédito.
    /// </summary>
    public class MovimientoTarjetaRegalo
    {
        [Key]
        public int MovimientoTarjetaRegaloId { get; set; }

        public int TarjetaRegaloId { get; set; }
        public TarjetaRegalo TarjetaRegalo { get; set; } = null!;

        [Required]
        public TipoMovimientoTarjetaRegalo Tipo { get; set; }

        [Range(0, double.MaxValue)]
        public decimal Monto { get; set; }

        public decimal SaldoResultante { get; set; }

        public int? PedidoId { get; set; }
        public Pedido? Pedido { get; set; }

        [Required]
        public DateTime Fecha { get; set; } = DateTime.Now;

        [MaxLength(200)]
        public string? Detalle { get; set; }
    }
}
