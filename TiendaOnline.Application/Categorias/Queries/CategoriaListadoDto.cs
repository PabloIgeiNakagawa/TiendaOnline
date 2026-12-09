namespace TiendaOnline.Application.Categorias.Queries
{
    public class CategoriaListadoDto
    {
        public int CategoriaId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public int? CategoriaPadreId { get; set; }
        public string? CategoriaPadreNombre { get; set; }
        public int CantidadProductos { get; set; }
        public int CantidadSubcategorias { get; set; }
        public bool Activa { get; set; }
    }
}
