using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Denominación del catálogo público de tarjetas de regalo. El admin edita
    /// esta lista; la compra solo acepta montos activos (el POST nunca define el
    /// precio, igual que el checkout).
    /// </summary>
    public class MontoTarjetaRegalo
    {
        [Key]
        public int MontoTarjetaRegaloId { get; set; }

        [Range(1, double.MaxValue)]
        public decimal Monto { get; set; }

        [Required]
        public bool Activo { get; set; } = true;

        public int Orden { get; set; }
    }
}
