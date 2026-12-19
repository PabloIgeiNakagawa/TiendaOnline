using TiendaOnline.Application.Payment;

namespace TiendaOnline.Application.Pedidos.Commands
{
    /// <summary>
    /// La creación desde el checkout: items consolidados, snapshot de precio
    /// efectivo (oferta vigente ?? lista) y el contrato para la preferencia de pago.
    /// </summary>
    public interface ICreacionPedidoService
    {
        Task<PedidoPagoDto> CrearPedidoYPrepararPagoAsync(CrearPedidoDto dto, CancellationToken ct = default);

        /// <summary>
        /// Encola la confirmación de pedido recién cuando el checkout verificó que
        /// el pedido sigue en pie: si la creación se compensa (falla la preferencia
        /// de pago), el cliente no recibe el aviso de un pedido cancelado.
        /// </summary>
        void EncolarConfirmacionPedido(PedidoPagoDto pedido);
    }
}
