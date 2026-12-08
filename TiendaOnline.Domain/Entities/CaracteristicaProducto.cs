using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Valor de un campo de ficha técnica en un producto (ej. "AM5" para el
    /// campo "Socket"). Una fila por campo y producto; el valor es texto
    /// libre y no participa de stock, precio ni checkout.
    /// </summary>
    public class CaracteristicaProducto
    {
        [Key]
        public int CaracteristicaProductoId { get; set; }

        [Required]
        public int ProductoId { get; set; }
        public Producto Producto { get; set; } = null!;

        [Required]
        public int CaracteristicaCategoriaId { get; set; }
        public CaracteristicaCategoria CaracteristicaCategoria { get; set; } = null!;

        [Required]
        public string Valor { get; set; } = string.Empty;
    }
}
