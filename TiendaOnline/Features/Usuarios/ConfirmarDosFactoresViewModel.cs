using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Features.Usuarios
{
    public class ConfirmarDosFactoresViewModel
    {
        public int UsuarioId { get; set; }
        public string Secreto { get; set; } = string.Empty;
        public string OtpauthUri { get; set; } = string.Empty;

        [Required(ErrorMessage = "Ingresá el código que muestra tu aplicación de autenticación.")]
        [Display(Name = "Código de verificación")]
        public string Codigo { get; set; } = string.Empty;
    }
}
