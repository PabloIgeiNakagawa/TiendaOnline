using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Features.Accounts
{
    public class DosFactoresViewModel
    {
        [Required(ErrorMessage = "Ingresá el código de tu aplicación de autenticación.")]
        [Display(Name = "Código de verificación")]
        public string Codigo { get; set; } = string.Empty;
    }
}
