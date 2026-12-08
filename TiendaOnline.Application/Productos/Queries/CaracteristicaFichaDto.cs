namespace TiendaOnline.Application.Productos.Queries
{
    /// <summary>
    /// Fila de la ficha técnica pública: rótulo del campo y valor cargado en
    /// el producto. Solo viajan los campos con valor.
    /// </summary>
    public record CaracteristicaFichaDto(string Nombre, string Valor);
}
