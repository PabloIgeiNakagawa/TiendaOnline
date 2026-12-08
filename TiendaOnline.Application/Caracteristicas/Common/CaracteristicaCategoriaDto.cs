namespace TiendaOnline.Application.Caracteristicas.Common
{
    /// <summary>
    /// Definición de un campo de la ficha técnica de una categoría. El nombre
    /// es el rótulo de la tabla pública; el valor lo carga el admin por producto.
    /// </summary>
    public record CaracteristicaCategoriaDto(
        int CaracteristicaCategoriaId,
        int CategoriaId,
        string Nombre,
        int Orden);
}
