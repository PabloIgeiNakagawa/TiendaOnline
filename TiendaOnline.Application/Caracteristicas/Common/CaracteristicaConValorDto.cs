namespace TiendaOnline.Application.Caracteristicas.Common
{
    /// <summary>
    /// Campo de la ficha técnica con el valor cargado en un producto (o null
    /// si todavía no tiene valor). Es el contrato que alimenta el formulario
    /// del producto y la tabla pública.
    /// </summary>
    public record CaracteristicaConValorDto(
        int CaracteristicaCategoriaId,
        string Nombre,
        int Orden,
        string? Valor);
}
