using TiendaOnline.Application.Resenas.Common;

namespace TiendaOnline.Features.Productos
{
    public class ResenasDeProductoViewModel
    {
        public int ProductoId { get; set; }
        public decimal Promedio { get; set; }
        public int Total { get; set; }
        public List<ResenaDto> Resenas { get; set; } = new();
        public bool PuedeResenar { get; set; }
        public MiResenaDto? MiResena { get; set; }
    }
}
