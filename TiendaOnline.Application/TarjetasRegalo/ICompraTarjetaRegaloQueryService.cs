using TiendaOnline.Domain.Entities;

namespace TiendaOnline.Application.TarjetasRegalo
{
    public interface ICompraTarjetaRegaloQueryService
    {
        Task<InstruccionesCompraTarjetaRegaloDto?> ObtenerInstruccionesAsync(int compraId, int usuarioId, CancellationToken ct = default);

        Task<CompraTarjetaRegaloDto?> ObtenerPorIdAsync(int compraId, CancellationToken ct = default);

        Task<List<CompraTarjetaRegaloDto>> ObtenerDelUsuarioAsync(int usuarioId, CancellationToken ct = default);

        Task<List<CompraTarjetaRegaloListadoDto>> ObtenerParaAdminAsync(
            EstadoCompraTarjetaRegalo? estado = null,
            CancellationToken ct = default);
    }
}
