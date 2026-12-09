using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using TiendaOnline.Application.Favoritos.Commands;
using TiendaOnline.Application.Favoritos.Queries;
using TiendaOnline.Domain.Exceptions;

namespace TiendaOnline.Features.Favoritos
{
    [Route("[controller]")]
    [Authorize]
    public class FavoritosController : Controller
    {
        private readonly IFavoritoQueryService _favoritoQueryService;
        private readonly IFavoritoCommandService _favoritoCommandService;

        public FavoritosController(
            IFavoritoQueryService favoritoQueryService,
            IFavoritoCommandService favoritoCommandService)
        {
            _favoritoQueryService = favoritoQueryService;
            _favoritoCommandService = favoritoCommandService;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var favoritos = await _favoritoQueryService
                .ObtenerFavoritosAsync(UsuarioId, HttpContext.RequestAborted);

            return View(favoritos);
        }

        // Toggle del corazón (catálogo, ficha y /Favoritos): el fetch del JS manda
        // el form con su antiforgery y el server responde siempre JSON.
        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("favoritos")]
        public async Task<IActionResult> Alternar(int productoId)
        {
            if (productoId <= 0)
                return BadRequest(new { mensaje = "Producto inválido." });

            try
            {
                var resultado = await _favoritoCommandService
                    .AlternarAsync(UsuarioId, productoId, HttpContext.RequestAborted);

                return Ok(new { esFavorito = resultado.EsFavorito, cantidad = resultado.Cantidad });
            }
            catch (DomainException ex)
            {
                return BadRequest(new { mensaje = ex.Message });
            }
        }

        // El id que manda es siempre el del claim: el [Authorize] garantiza el usuario.
        private int UsuarioId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    }
}
