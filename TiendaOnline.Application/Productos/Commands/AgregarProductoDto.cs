namespace TiendaOnline.Application.Productos.Commands
{
    public class AgregarProductoDto
    {
        public string Nombre { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public decimal Precio { get; set; }
        public int Stock { get; set; }
        public int CategoriaId { get; set; }
        public Stream? ImagenStream { get; set; }
        public string? NombreArchivo { get; set; }
        public List<ArchivoImagenDto>? ImagenesAdicionales { get; set; }
        public List<CaracteristicaValorDto>? Caracteristicas { get; set; }
    }
}
