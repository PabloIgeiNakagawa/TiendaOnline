using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tesoreria.Application.Common;

namespace Tesoreria.Web.Controllers
{
    public record UsuarioSesionDto(int UsuarioId, string Nombre, string Email, string Rol, string TiendaUrl);

    /// <summary>
    /// Sesión del backoffice. No hay login local: la identidad entra por el SSO
    /// firmado de la tienda (/sso). Estos endpoints solo leen la cookie y la cierran.
    /// </summary>
    [ApiController]
    [Route("api/auth")]
    public class AuthController : ControllerBase
    {
        [HttpGet("me")]
        [Authorize]
        public ActionResult<UsuarioSesionDto> Me(IOptions<TiendaSettings> tienda)
            => Ok(new UsuarioSesionDto(
                int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0,
                User.FindFirstValue(ClaimTypes.Name) ?? "",
                User.FindFirstValue(ClaimTypes.Email) ?? "",
                User.FindFirstValue(ClaimTypes.Role) ?? "",
                tienda.Value.BaseUrl.Trim().TrimEnd('/')));

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return NoContent();
        }
    }
}
