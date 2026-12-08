using TiendaOnline.Application.Caracteristicas.Common;
using TiendaOnline.Application.Categorias.Common;

namespace TiendaOnline.Features.Caracteristicas
{
    public class CaracteristicaListadoViewModel
    {
        public int? CategoriaId { get; set; }
        public string? CategoriaNombre { get; set; }
        public List<CategoriaDto> Categorias { get; set; } = new();
        public List<CaracteristicaCategoriaDto> Caracteristicas { get; set; } = new();
    }
}
