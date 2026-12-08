namespace TiendaOnline.Features.Productos.Admin
{
    /// <summary>
    /// Valor de un campo de ficha técnica dentro del formulario del producto.
    /// Los inputs los arma el JS sobre la lista que devuelve
    /// /admin/caracteristicas/PorCategoria.
    /// </summary>
    public class CaracteristicaValorViewModel
    {
        public int CaracteristicaCategoriaId { get; set; }
        public string? Valor { get; set; }
    }
}
