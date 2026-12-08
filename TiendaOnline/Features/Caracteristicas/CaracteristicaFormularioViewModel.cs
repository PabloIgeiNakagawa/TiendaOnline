using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Features.Caracteristicas
{
    public class CaracteristicaFormularioViewModel
    {
        public int CaracteristicaCategoriaId { get; set; }

        public int CategoriaId { get; set; }

        [Required(ErrorMessage = "El nombre de la característica es obligatorio.")]
        [MaxLength(100, ErrorMessage = "El nombre no puede superar los 100 caracteres.")]
        public string Nombre { get; set; } = string.Empty;

        [Range(0, 9999, ErrorMessage = "El orden tiene que estar entre 0 y 9999.")]
        public int Orden { get; set; }
    }
}
