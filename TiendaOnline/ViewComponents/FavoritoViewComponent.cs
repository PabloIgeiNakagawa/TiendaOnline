using Microsoft.AspNetCore.Mvc;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Favoritos.Queries;

namespace TiendaOnline.ViewComponents
{
    /// <summary>
    /// Badge de favoritos de la navbar: una query COUNT por render; anónimo
    /// devuelve 0 y el parcial no dibuja nada.
    /// </summary>
    public class FavoritosHeaderViewComponent : ViewComponent
    {
        private const string CacheDelRequest = "badge-favoritos";

        private readonly IFavoritoQueryService _favoritoQueryService;
        private readonly IUserSessionService _userSessionService;

        public FavoritosHeaderViewComponent(
            IFavoritoQueryService favoritoQueryService,
            IUserSessionService userSessionService)
        {
            _favoritoQueryService = favoritoQueryService;
            _userSessionService = userSessionService;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            var usuarioId = _userSessionService.GetUserId();
            if (usuarioId is null) return View(0);

            // El badge se pinta en el encabezado de escritorio y en la barra móvil:
            // el mismo render lo pide dos veces. La cuenta se calcula una sola vez
            // por request; en una página normal los favoritos no cambian a mitad
            // del render.
            if (ViewContext.HttpContext.Items[CacheDelRequest] is int cacheada)
                return View(cacheada);

            var cantidad = await _favoritoQueryService.ContarAsync(usuarioId.Value);
            ViewContext.HttpContext.Items[CacheDelRequest] = cantidad;
            return View(cantidad);
        }
    }
}
