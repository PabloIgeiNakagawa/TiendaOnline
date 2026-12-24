namespace TiendaOnline.Application.TarjetasRegalo
{
    public interface ITarjetaRegaloCommandService
    {
        /// <summary>Emisión manual/cortesía desde el panel: monto libre y vencimiento opcional.</summary>
        Task<TarjetaRegaloDto> EmitirManualAsync(EmisionManualTarjetaRegaloDto dto, CancellationToken ct = default);

        /// <summary>Anula una tarjeta nunca usada o ya agotada. Con saldo parcial no se permite.</summary>
        Task AnularAsync(int tarjetaRegaloId, CancellationToken ct = default);

        /// <summary>Job diario: marca Vencida las activas con fecha pasada (no toca el saldo).</summary>
        Task<int> MarcarVencidasAsync(CancellationToken ct = default);

        /// <summary>
        /// Débito del canje con claim condicional (saldo suficiente + vigente) en
        /// una sola instrucción. Lanza si otra operación se quedó con el saldo.
        /// </summary>
        Task AplicarCanjeAsync(int tarjetaRegaloId, int pedidoId, decimal monto, CancellationToken ct = default);

        /// <summary>
        /// Devuelve a la misma tarjeta el monto de un pedido cancelado, vencido o
        /// rechazado. Si la tarjeta fue anulada mientras el pedido estaba en
        /// curso, crea una nueva con el saldo y devuelve su DTO para que el caller
        /// avise al destinatario después del commit; en el resto devuelve null.
        /// </summary>
        Task<TarjetaRegaloDto?> RevertirCanjeAsync(int tarjetaRegaloId, int pedidoId, decimal monto, CancellationToken ct = default);
    }
}
