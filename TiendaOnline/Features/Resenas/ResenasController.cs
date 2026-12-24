using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using TiendaOnline.Application.Resenas.Commands;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.Resenas
{
    [Route("[controller]")]
    [Authorize]
    public class ResenasController : Controller
    {
        private readonly IResenaCommandService _resenaCommandService;
        private readonly ILogger<ResenasController> _logger;

        public ResenasController(IResenaCommandService resenaCommandService, ILogger<ResenasController> logger)
        {
            _resenaCommandService = resenaCommandService;
            _logger = logger;
        }

        // Form de la ficha (PRG): el usuario logueado publica o edita su reseña y
        // vuelve a /Productos/Detalles con flash. El id del usuario sale del claim.
        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("resenas")]
        public async Task<IActionResult> Guardar(int productoId, int puntuacion, string? comentario)
        {
            if (productoId <= 0)
                return BadRequest();

            try
            {
                var resultado = await _resenaCommandService.GuardarAsync(
                    UsuarioId,
                    new GuardarResenaDto(productoId, puntuacion, comentario),
                    HttpContext.RequestAborted);

                TempData.SetMensajeExito(resultado.EsNueva
                    ? "Tu reseña se publicó correctamente."
                    : "Tu reseña se actualizó correctamente.");
            }
            catch (ProductoNoEncontradoException ex)
            {
                TempData.SetMensajeError(ex.Message);
                return RedirectToAction("Index", "Productos");
            }
            catch (DomainException ex)
            {
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al guardar la reseña del producto {ProductoId} por el usuario {UsuarioId}",
                    productoId, UsuarioId);
                TempData.SetMensajeError("No pudimos guardar tu reseña. Intentá de nuevo.");
            }

            return Redirect(VolverALaFicha(productoId));
        }

        private string VolverALaFicha(int productoId)
            => $"{Url.Action("Detalles", "Productos", new { id = productoId })}#resenas";

        private int UsuarioId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    }
}
