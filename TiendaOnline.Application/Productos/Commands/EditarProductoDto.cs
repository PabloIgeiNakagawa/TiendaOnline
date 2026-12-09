namespace TiendaOnline.Application.Productos.Commands
{
    public class EditarProductoDto
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public decimal Precio { get; set; }
        public int CategoriaId { get; set; }
        public Stream? ImagenStream { get; set; }
        public string? NombreArchivo { get; set; }
        public List<ArchivoImagenDto>? ImagenesAdicionalesNuevas { get; set; }
        public List<CaracteristicaValorDto>? Caracteristicas { get; set; }

        // La sección de especificaciones se renderizó en el cliente: el POST trae
        // el set completo y se reemplaza. Sin esta señal (JS caído) los valores
        // actuales de la misma categoría no se tocan.
        public bool SincronizarCaracteristicas { get; set; }
    }
}
