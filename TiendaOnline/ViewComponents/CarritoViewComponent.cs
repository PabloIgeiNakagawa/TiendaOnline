using Microsoft.AspNetCore.Mvc;
using TiendaOnline.Application.Carritos;

namespace TiendaOnline.ViewComponents
{
    public class CarritoHeaderViewComponent : ViewComponent
    {
        private const string CacheDelRequest = "badge-carrito";

        private readonly ICarritoService _carritoService;

        public CarritoHeaderViewComponent(ICarritoService carritoService)
        {
            _carritoService = carritoService;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            // El encabezado de escritorio y la barra móvil comparten el badge:
            // una sola lectura del carrito por request (BD para logueados).
            if (ViewContext.HttpContext.Items[CacheDelRequest] is int cacheada)
                return View(cacheada);

            var cantidad = await _carritoService.ObtenerCantidadTotalAsync();
            ViewContext.HttpContext.Items[CacheDelRequest] = cantidad;
            return View(cantidad);
        }
    }
}