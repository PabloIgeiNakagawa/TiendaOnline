using TiendaOnline.Application.Resenas.Common;

namespace TiendaOnline.Application.Resenas.Queries
{
    public interface IResenaQueryService
    {
        /// <summary>Promedio, total y listado público de reseñas de un producto (más recientes primero).</summary>
        Task<ResumenResenasDto> ObtenerResumenAsync(int productoId, CancellationToken ct = default);

        /// <summary>
        /// Estado del usuario frente a la sección: si tiene compra entregada del
        /// producto (puede publicar o editar) y su reseña si ya existe.
        /// </summary>
        Task<EstadoResenaUsuarioDto> ObtenerEstadoUsuarioAsync(int usuarioId, int productoId, CancellationToken ct = default);
    }
}
