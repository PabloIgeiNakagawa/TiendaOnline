using TiendaOnline.Application.Caracteristicas.Common;

namespace TiendaOnline.Application.Caracteristicas.Queries
{
    public interface ICaracteristicaQueryService
    {
        Task<IEnumerable<CaracteristicaCategoriaDto>> ObtenerPorCategoriaAsync(int categoriaId, CancellationToken ct = default);

        /// <summary>
        /// Campos de la categoría con el valor que tiene el producto (null si no
        /// tiene). Sin producto devuelve los campos con valor vacío.
        /// </summary>
        Task<IEnumerable<CaracteristicaConValorDto>> ObtenerConValoresDeProductoAsync(int categoriaId, int? productoId, CancellationToken ct = default);
    }
}
