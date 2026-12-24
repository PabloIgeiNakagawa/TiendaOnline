namespace TiendaOnline.Application.TarjetasRegalo
{
    /// <summary>Catálogo de denominaciones que el admin edita y la compra pública consume.</summary>
    public interface IMontoTarjetaRegaloService
    {
        Task<List<MontoTarjetaRegaloDto>> ObtenerTodosAsync(CancellationToken ct = default);
        Task<List<MontoTarjetaRegaloDto>> ObtenerActivosAsync(CancellationToken ct = default);
        Task<int> CrearAsync(CrearMontoTarjetaRegaloDto dto, CancellationToken ct = default);
        Task EditarAsync(int montoTarjetaRegaloId, EditarMontoTarjetaRegaloDto dto, CancellationToken ct = default);
    }
}
