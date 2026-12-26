using TiendaOnline.Application.Categorias.Common;
using TiendaOnline.Application.Productos.Queries;

namespace TiendaOnline.Features.Home
{
    public class HomeViewModel
    {
        public List<CategoriaDto> Categorias { get; set; } = new();
        public List<ProductoDto> Productos { get; set; } = new();
    }
}
