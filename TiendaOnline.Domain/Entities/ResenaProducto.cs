using System.ComponentModel.DataAnnotations;

namespace TiendaOnline.Domain.Entities
{
    /// <summary>
    /// Reseña de un producto escrita por quien lo compró y lo recibió. Una fila por
    /// (usuario, producto): el índice único es la última línea contra duplicados y
    /// el guard de compra entregada vive en el command service. Si el pedido que la
    /// habilitó desaparece, la reseña queda viva sin ese contexto (SetNull).
    /// </summary>
    public class ResenaProducto
    {
        public int ResenaProductoId { get; set; }

        public int UsuarioId { get; set; }
        public Usuario? Usuario { get; set; }

        public int ProductoId { get; set; }
        public Producto? Producto { get; set; }

        public int? PedidoId { get; set; }
        public Pedido? Pedido { get; set; }

        [Range(1, 5)]
        public int Puntuacion { get; set; }

        [MaxLength(1000)]
        public string? Comentario { get; set; }

        public DateTime FechaCreacion { get; set; } = DateTime.Now;

        public DateTime? FechaEdicion { get; set; }
    }
}
