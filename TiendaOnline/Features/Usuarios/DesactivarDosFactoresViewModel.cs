using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Features.Usuarios
{
    public class DesactivarDosFactoresViewModel
    {
        [Required(ErrorMessage = "Ingresá tu contraseña actual.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña actual")]
        public string Password { get; set; } = string.Empty;
    }
}
