using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TiendaOnline.Application.Categorias.Queries;
using TiendaOnline.Application.Favoritos.Queries;
using TiendaOnline.Application.Productos.Queries;
using TiendaOnline.Application.Resenas.Queries;

namespace TiendaOnline.Features.Productos
{
    [Route("[controller]")]
    public class ProductosController : Controller
    {
        private readonly IProductoQueryService _productoQueryService;
        private readonly ICategoriaQueryService _categoriaQueryService;
        private readonly IFavoritoQueryService _favoritoQueryService;
        private readonly IResenaQueryService _resenaQueryService;

        public ProductosController(
            IProductoQueryService productoQueryService,
            ICategoriaQueryService categoriaQueryService,
            IFavoritoQueryService favoritoQueryService,
            IResenaQueryService resenaQueryService)
        {
            _productoQueryService = productoQueryService;
            _categoriaQueryService = categoriaQueryService;
            _favoritoQueryService = favoritoQueryService;
            _resenaQueryService = resenaQueryService;
        }

        [HttpGet]
        public async Task<IActionResult> Index([FromQuery] ObtenerProductosCatalogoRequest request)
        {
            var productosPaginados = await _productoQueryService.ObtenerProductosCatalogoAsync(request, HttpContext.RequestAborted);

            var categoriasRaiz = await _categoriaQueryService.ObtenerCategoriasRaizAsync(HttpContext.RequestAborted);

            var viewModel = new ProductoIndexViewModel
            {
                Paginacion = productosPaginados,
                Busqueda = request.Busqueda ?? string.Empty,
                CategoriaId = request.CategoriaId,
                PrecioMin = request.PrecioMin,
                PrecioMax = request.PrecioMax,
                Orden = request.Orden,
                CategoriasRaiz = categoriasRaiz.ToList(),
                MostrarFavoritos = UsuarioId is not null
            };

            if (UsuarioId is int usuarioId)
            {
                viewModel.Favoritos = await _favoritoQueryService
                    .ObtenerIdsFavoritosAsync(usuarioId, HttpContext.RequestAborted);
            }

            return View(viewModel);
        }

        // Sugerencias del buscador de la navbar: la misma consulta del catálogo
        // (busca por nombre/descripción) recortada a 6. Devuelve HTML armado por
        // Razor (auto-escapado) que el JS de _TiendaNavbar pega debajo del input.
        [HttpGet("Sugerencias")]
        public async Task<IActionResult> Sugerencias([FromQuery] string? busqueda)
        {
            var termino = busqueda?.Trim();
            if (string.IsNullOrEmpty(termino) || termino.Length < 2)
                return Content(string.Empty);

            if (termino.Length > 100) termino = termino[..100];

            var resultado = await _productoQueryService.ObtenerProductosCatalogoAsync(
                new ObtenerProductosCatalogoRequest { Busqueda = termino, Cantidad = 6 },
                HttpContext.RequestAborted);

            return PartialView("_SugerenciasBusqueda", resultado.Items.ToList());
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> Detalles(int id)
        {
            if (id <= 0)
                return BadRequest();

            var producto = await _productoQueryService.ObtenerProductoAsync(id, HttpContext.RequestAborted);

            if (producto is null)
                return NotFound();

            var usuarioActual = UsuarioId;
            var resumenResenas = await _resenaQueryService
                .ObtenerResumenAsync(producto.ProductoId, HttpContext.RequestAborted);
            var estadoResenas = usuarioActual is int usuarioId
                ? await _resenaQueryService.ObtenerEstadoUsuarioAsync(usuarioId, producto.ProductoId, HttpContext.RequestAborted)
                : null;

            var vm = new DetallesViewModel
            {
                ProductoId = producto.ProductoId,
                Nombre = producto.Nombre,
                Descripcion = producto.Descripcion,
                Precio = producto.Precio,
                PrecioOferta = producto.PrecioOferta,
                FechaFinOferta = producto.FechaFinOferta,
                Stock = producto.Stock,
                ImagenUrl = producto.ImagenUrl,
                Imagenes = producto.Imagenes?.Select(i => i.Url).ToList(),
                CategoriaNombre = producto.CategoriaNombre,
                CategoriaId = producto.CategoriaId,
                Caracteristicas = producto.Caracteristicas,
                EsFavorito = usuarioActual is int usuarioFavorito
                    && await _favoritoQueryService.EsFavoritoAsync(usuarioFavorito, producto.ProductoId, HttpContext.RequestAborted),
                Resenas = new ResenasDeProductoViewModel
                {
                    ProductoId = producto.ProductoId,
                    Promedio = resumenResenas.Promedio,
                    Total = resumenResenas.Total,
                    Resenas = resumenResenas.Resenas,
                    PuedeResenar = estadoResenas?.PuedeResenar ?? false,
                    MiResena = estadoResenas?.MiResena
                }
            };
            return View(vm);
        }

        // Null en anónimo: la vista no dibuja el corazón y no hay query de favoritos.
        private int? UsuarioId =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }
}

