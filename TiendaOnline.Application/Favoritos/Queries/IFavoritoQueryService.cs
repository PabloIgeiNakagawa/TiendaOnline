using TiendaOnline.Application.Favoritos.Common;

namespace TiendaOnline.Application.Favoritos.Queries
{
    public interface IFavoritoQueryService
    {
        /// <summary>Favoritos del usuario (solo productos activos), el más reciente primero.</summary>
        Task<List<FavoritoDto>> ObtenerFavoritosAsync(int usuarioId, CancellationToken ct = default);

        /// <summary>Ids guardados por el usuario: pinta los corazones del catálogo sin N+1.</summary>
        Task<HashSet<int>> ObtenerIdsFavoritosAsync(int usuarioId, CancellationToken ct = default);

        /// <summary>Total de favoritos activos: badge de la navbar.</summary>
        Task<int> ContarAsync(int usuarioId, CancellationToken ct = default);

        /// <summary>Estado puntual para la ficha del producto.</summary>
        Task<bool> EsFavoritoAsync(int usuarioId, int productoId, CancellationToken ct = default);
    }
}
