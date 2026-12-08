namespace TiendaOnline.Application.Productos.Commands
{
    /// <summary>
    /// Valor de un campo de ficha técnica que llega desde el formulario del
    /// producto. El service descarta los vacíos y valida que el id pertenezca
    /// a la categoría del producto.
    /// </summary>
    public class CaracteristicaValorDto
    {
        public int CaracteristicaCategoriaId { get; set; }
        public string? Valor { get; set; }
    }
}
