using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.TarjetasRegalo
{
    public class CompraTarjetaRegaloQueryService : ICompraTarjetaRegaloQueryService
    {
        private const int MaximoListado = 500;
        private readonly TiendaContext _context;
        private readonly IAppSettingsService _appSettings;

        public CompraTarjetaRegaloQueryService(TiendaContext context, IAppSettingsService appSettings)
        {
            _context = context;
            _appSettings = appSettings;
        }

        public async Task<InstruccionesCompraTarjetaRegaloDto?> ObtenerInstruccionesAsync(
            int compraId,
            int usuarioId,
            CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId
                    && c.UsuarioId == usuarioId
                    && c.MetodoPago == MetodoPago.Transferencia, ct);

            if (compra is null)
                return null;

            return new InstruccionesCompraTarjetaRegaloDto(
                compra.CompraTarjetaRegaloId,
                compra.Total,
                _appSettings.GetValue(AppSettingsKeys.TransferenciaCbu),
                _appSettings.GetValue(AppSettingsKeys.TransferenciaAlias),
                _appSettings.GetValue(AppSettingsKeys.TransferenciaTitular));
        }

        public async Task<CompraTarjetaRegaloDto?> ObtenerPorIdAsync(int compraId, CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId, ct);

            return compra is null ? null : Mapear(compra);
        }

        public async Task<List<CompraTarjetaRegaloDto>> ObtenerDelUsuarioAsync(int usuarioId, CancellationToken ct = default)
        {
            var compras = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .Where(c => c.UsuarioId == usuarioId)
                .OrderByDescending(c => c.FechaCompra)
                .Take(MaximoListado)
                .ToListAsync(ct);

            return compras.Select(Mapear).ToList();
        }

        public async Task<List<CompraTarjetaRegaloListadoDto>> ObtenerParaAdminAsync(
            EstadoCompraTarjetaRegalo? estado = null,
            CancellationToken ct = default)
        {
            var query = _context.ComprasTarjetaRegalo.AsNoTracking();

            if (estado.HasValue)
                query = query.Where(c => c.Estado == estado.Value);

            return await query
                .OrderByDescending(c => c.FechaCompra)
                .Take(MaximoListado)
                .Select(c => new CompraTarjetaRegaloListadoDto(
                    c.CompraTarjetaRegaloId,
                    c.Usuario.Nombre + " " + c.Usuario.Apellido,
                    c.Usuario.Email,
                    c.DestinatarioEmail,
                    c.Total,
                    c.Cantidad,
                    c.MetodoPago,
                    c.Estado,
                    c.FechaCompra,
                    c.ComprobanteUrl))
                .ToListAsync(ct);
        }

        private static CompraTarjetaRegaloDto Mapear(CompraTarjetaRegalo c) => new(
            c.CompraTarjetaRegaloId,
            c.UsuarioId,
            c.MontoUnitario,
            c.Cantidad,
            c.Total,
            c.MetodoPago,
            c.Estado,
            c.DestinatarioNombre,
            c.DestinatarioEmail,
            c.Mensaje,
            c.FechaCompra,
            c.FechaPago,
            c.ComprobanteUrl);
    }
}
