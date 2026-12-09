namespace TiendaOnline.Application.Favoritos.Common
{
    /// <summary>
    /// Producto guardado por el usuario, con lo justo para la card de /Favoritos
    /// (mismo criterio de precio efectivo que el catálogo: oferta vigente ?? lista).
    /// </summary>
    public record FavoritoDto(
        int ProductoId,
        string Nombre,
        decimal Precio,
        decimal? PrecioOferta,
        DateTime? FechaFinOferta,
        string? ImagenUrl,
        int Stock,
        string CategoriaNombre);
}
