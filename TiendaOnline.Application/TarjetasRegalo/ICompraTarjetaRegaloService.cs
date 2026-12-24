namespace TiendaOnline.Application.TarjetasRegalo
{
    public interface ICompraTarjetaRegaloService
    {
        /// <summary>Crea la compra pendiente (el monto sale del catálogo, nunca del POST).</summary>
        Task<CompraTarjetaRegaloPagoDto> CrearCompraAsync(CrearCompraTarjetaRegaloDto dto, int usuarioId, CancellationToken ct = default);

        /// <summary>Datos para reintentar el pago (ownership por usuario).</summary>
        Task<CompraTarjetaRegaloPagoDto?> ObtenerParaPagoAsync(int compraId, int usuarioId, CancellationToken ct = default);

        /// <summary>
        /// Confirmación idempotente del pago: emite las tarjetas, encola el email
        /// y el evento contable una sola vez. Devuelve false si el monto no cierra
        /// o la compra ya no está pendiente.
        /// </summary>
        Task<bool> ConfirmarPagoAsync(int compraId, decimal montoPagado, string? transaccionPagoId, CancellationToken ct = default);

        Task AdjuntarComprobanteAsync(int compraId, int usuarioId, string url, CancellationToken ct = default);

        Task<bool> AprobarTransferenciaAsync(int compraId, CancellationToken ct = default);

        Task RechazarTransferenciaAsync(int compraId, string motivo, CancellationToken ct = default);

        /// <summary>Job de vencimiento: las compras pendientes de más de 24 h se rechazan.</summary>
        Task<int> CancelarVencidasAsync(CancellationToken ct = default);
    }
}
