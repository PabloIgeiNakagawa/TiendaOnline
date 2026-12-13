using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TiendaOnline.Application.Tesoreria;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.Tesoreria
{
    /// <summary>
    /// Puente de acceso al backoffice de Tesorería: el admin logueado en la tienda
    /// recibe un redirect con un token firmado de corta vida; Tesorería lo valida
    /// y abre su propia sesión. No hay usuarios ni contraseñas duplicados: la
    /// identidad es siempre la de la tienda.
    /// </summary>
    [Route("admin/tesoreria")]
    [Authorize(Roles = "Administrador")]
    public class TesoreriaController : Controller
    {
        private readonly ITesoreriaSsoService _sso;
        private readonly ILogger<TesoreriaController> _logger;

        public TesoreriaController(ITesoreriaSsoService sso, ILogger<TesoreriaController> logger)
        {
            _sso = sso;
            _logger = logger;
        }

        [HttpGet("")]
        public IActionResult Index()
        {
            var usuarioId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
            var url = _sso.ArmarUrlDeAcceso(
                usuarioId,
                User.FindFirstValue(ClaimTypes.Name) ?? "",
                User.FindFirstValue(ClaimTypes.Email) ?? "",
                "Aprobador");

            if (url is null)
            {
                _logger.LogWarning("No se pudo abrir Tesorería: falta Tesoreria:BaseUrl o Tesoreria:ApiKey.");
                TempData.SetMensajeError("Tesorería no está configurada (BaseUrl o clave compartida).");
                return RedirectToAction("IndexAdmin", "Home");
            }

            return Redirect(url);
        }
    }
}
