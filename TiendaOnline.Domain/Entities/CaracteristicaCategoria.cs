using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Campo de la ficha técnica que define una categoría (ej. "Socket",
    /// "Memoria"). El admin carga el valor por producto; la ficha pública
    /// muestra los campos de la categoría directa del producto, en el orden
    /// configurado acá.
    /// </summary>
    public class CaracteristicaCategoria
    {
        [Key]
        public int CaracteristicaCategoriaId { get; set; }

        [Required]
        public int CategoriaId { get; set; }
        public Categoria Categoria { get; set; } = null!;

        [Required]
        public string Nombre { get; set; } = string.Empty;

        public int Orden { get; set; }

        public ICollection<CaracteristicaProducto> Valores { get; set; } = new List<CaracteristicaProducto>();
    }
}
