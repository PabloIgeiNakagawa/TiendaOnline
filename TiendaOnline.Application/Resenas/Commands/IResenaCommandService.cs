using TiendaOnline.Application.Resenas.Common;

namespace TiendaOnline.Application.Resenas.Commands
{
    public interface IResenaCommandService
    {
        /// <summary>
        /// Crea o actualiza (una por usuario/producto) la reseña del producto.
        /// Exige que el usuario tenga un pedido entregado y aprobado con ese
        /// producto; si no, lanza ResenaNoValidaException. Puntuación 1..5 y
        /// comentario opcional de hasta 1000 caracteres.
        /// </summary>
        Task<ResultadoResena> GuardarAsync(int usuarioId, GuardarResenaDto dto, CancellationToken ct = default);
    }
}
