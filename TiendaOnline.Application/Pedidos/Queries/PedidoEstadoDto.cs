namespace TiendaOnline.Application.Pedidos.Queries
{
    /// <summary>
    /// Estados mínimos para decidir una acción sobre el pedido sin cargar su detalle.
    /// </summary>
    public record PedidoEstadoDto(int EstadoId, int EstadoPagoId);
}
