using TiendaOnline.Domain.Entities;

namespace TiendaOnline.Application.TarjetasRegalo
{
    public interface ITarjetaRegaloQueryService
    {
        /// <summary>Tarjetas del usuario logueado: las que compró o que lo tienen de destinatario.</summary>
        Task<List<TarjetaRegaloDto>> ObtenerDelUsuarioAsync(int usuarioId, string email, CancellationToken ct = default);

        Task<TarjetaRegaloDto?> ObtenerPorIdAsync(int tarjetaRegaloId, CancellationToken ct = default);

        /// <summary>Validación del checkout: solo tarjetas vigentes con saldo.</summary>
        Task<ValidacionTarjetaRegaloDto> ValidarParaCheckoutAsync(string? codigo, decimal total, CancellationToken ct = default);

        Task<List<TarjetaRegaloDto>> ObtenerParaAdminAsync(
            EstadoTarjetaRegalo? estado = null,
            string? email = null,
            string? codigo = null,
            CancellationToken ct = default);

        Task<List<MovimientoTarjetaRegaloDto>> ObtenerMovimientosAsync(int tarjetaRegaloId, CancellationToken ct = default);
    }
}
