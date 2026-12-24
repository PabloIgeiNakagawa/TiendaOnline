using TiendaOnline.Application.Productos.Queries;

namespace TiendaOnline.Features.Productos
{
    public class DetallesViewModel
    {
        public int ProductoId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public decimal Precio { get; set; } // precio de lista
        public decimal? PrecioOferta { get; set; } // oferta vigente si hay; el precio grande de la ficha es PrecioOferta ?? Precio
        public DateTime? FechaFinOferta { get; set; }
        public int Stock { get; set; }
        public string ImagenUrl { get; set; } = string.Empty;
        public List<string>? Imagenes { get; set; } // extras de la galería (la principal vive en ImagenUrl)
        public string CategoriaNombre { get; set; } = string.Empty;
        public int CategoriaId { get; set; }
        public List<CaracteristicaFichaDto> Caracteristicas { get; set; } = new();
        public bool EsFavorito { get; set; }
        public ResenasDeProductoViewModel Resenas { get; set; } = new();
    }
}
