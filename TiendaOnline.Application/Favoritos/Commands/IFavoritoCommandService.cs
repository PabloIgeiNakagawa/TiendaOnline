using TiendaOnline.Application.Favoritos.Common;

namespace TiendaOnline.Application.Favoritos.Commands
{
    public interface IFavoritoCommandService
    {
        /// <summary>
        /// Guarda o quita el producto de favoritos del usuario y devuelve el estado
        /// resultante. Un producto inexistente o inactivo lanza DomainException.
        /// </summary>
        Task<ResultadoFavorito> AlternarAsync(int usuarioId, int productoId, CancellationToken ct = default);
    }
}
