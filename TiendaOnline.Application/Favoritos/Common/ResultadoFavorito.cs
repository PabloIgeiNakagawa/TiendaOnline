namespace TiendaOnline.Application.Favoritos.Common
{
    /// <summary>
    /// Estado resultante del toggle: si el producto quedó guardado y el total de
    /// favoritos del usuario (el badge de la navbar se actualiza sin recargar).
    /// </summary>
    public record ResultadoFavorito(bool EsFavorito, int Cantidad);
}
