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

            var cantidad = await _favoritoQueryService.ContarAsync(usuarioId.Value);
            return View(cantidad);
        }
    }
}
