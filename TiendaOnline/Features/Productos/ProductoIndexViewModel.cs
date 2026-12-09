using TiendaOnline.Application.Categorias.Common;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.Productos.Queries;

namespace TiendaOnline.Features.Productos
{
    public class ProductoIndexViewModel
    {
        public PagedResult<ProductoDto> Paginacion { get; set; } = null!;

        // Filtros
        public string Busqueda { get; set; } = string.Empty;
        public int? CategoriaId { get; set; }
        public decimal? PrecioMin { get; set; }
        public decimal? PrecioMax { get; set; }
        public string Orden { get; set; } = string.Empty;

        // Datos para los componentes de la vista
        public List<CategoriaDto> CategoriasRaiz { get; set; } = new();

        // Corazones del catálogo: ids que el usuario ya guardó (vacío en anónimo).
        public HashSet<int> Favoritos { get; set; } = new();
        public bool MostrarFavoritos { get; set; }
    }
}
