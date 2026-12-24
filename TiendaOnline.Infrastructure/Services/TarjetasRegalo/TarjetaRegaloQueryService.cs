using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.TarjetasRegalo
{
    public class TarjetaRegaloQueryService : ITarjetaRegaloQueryService
    {
        private const int MaximoListado = 500;
        private readonly TiendaContext _context;

        public TarjetaRegaloQueryService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<List<TarjetaRegaloDto>> ObtenerDelUsuarioAsync(int usuarioId, string email, CancellationToken ct = default)
        {
            var tarjetas = await _context.TarjetasRegalo
                .AsNoTracking()
                .Where(t => t.CompradorUsuarioId == usuarioId || t.DestinatarioEmail == email)
                .OrderByDescending(t => t.FechaEmision)
                .Take(MaximoListado)
                .ToListAsync(ct);

            return tarjetas.Select(Mapear).ToList();
        }

        public async Task<TarjetaRegaloDto?> ObtenerPorIdAsync(int tarjetaRegaloId, CancellationToken ct = default)
        {
            var tarjeta = await _context.TarjetasRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.TarjetaRegaloId == tarjetaRegaloId, ct);

            return tarjeta is null ? null : Mapear(tarjeta);
        }

        public async Task<ValidacionTarjetaRegaloDto> ValidarParaCheckoutAsync(string? codigo, decimal total, CancellationToken ct = default)
        {
            var normalizado = CodigoTarjetaRegalo.Normalizar(codigo);
            if (normalizado is null)
                return new ValidacionTarjetaRegaloDto(false, 0, 0, "Ingresá un código de tarjeta válido.");

            var tarjeta = await _context.TarjetasRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Codigo == normalizado, ct);

            if (tarjeta is null || !tarjeta.EstaVigente(DateTime.Now))
                return new ValidacionTarjetaRegaloDto(false, 0, 0, "La tarjeta no está disponible.");

            var aplicable = total > 0 ? Math.Min(tarjeta.Saldo, decimal.Round(total, 2)) : 0;
            return new ValidacionTarjetaRegaloDto(true, tarjeta.Saldo, aplicable, string.Empty);
        }

        public async Task<List<TarjetaRegaloDto>> ObtenerParaAdminAsync(
            EstadoTarjetaRegalo? estado = null,
            string? email = null,
            string? codigo = null,
            CancellationToken ct = default)
        {
            var query = _context.TarjetasRegalo.AsNoTracking();

            if (estado.HasValue)
                query = query.Where(t => t.Estado == estado.Value);

            if (!string.IsNullOrWhiteSpace(email))
            {
                var emailLimpio = email.Trim();
                query = query.Where(t => t.DestinatarioEmail.Contains(emailLimpio));
            }

            if (!string.IsNullOrWhiteSpace(codigo))
            {
                var normalizado = CodigoTarjetaRegalo.Normalizar(codigo);
                // Un filtro de código inválido no puede degradar a "todas": devuelve vacío.
                if (normalizado is null)
                    return new List<TarjetaRegaloDto>();
                query = query.Where(t => t.Codigo == normalizado);
            }

            var tarjetas = await query
                .OrderByDescending(t => t.FechaEmision)
                .Take(MaximoListado)
                .ToListAsync(ct);

            return tarjetas.Select(Mapear).ToList();
        }

        public async Task<List<MovimientoTarjetaRegaloDto>> ObtenerMovimientosAsync(int tarjetaRegaloId, CancellationToken ct = default)
            => await _context.MovimientosTarjetaRegalo
                .AsNoTracking()
                .Where(m => m.TarjetaRegaloId == tarjetaRegaloId)
                .OrderByDescending(m => m.Fecha)
                .Select(m => new MovimientoTarjetaRegaloDto(
                    m.MovimientoTarjetaRegaloId,
                    m.Tipo,
                    m.Monto,
                    m.SaldoResultante,
                    m.PedidoId,
                    m.Fecha,
                    m.Detalle))
                .ToListAsync(ct);

        private static TarjetaRegaloDto Mapear(TarjetaRegalo t) => new(
            t.TarjetaRegaloId,
            t.Codigo,
            CodigoTarjetaRegalo.Enmascarar(t.Codigo),
            t.MontoInicial,
            t.Saldo,
            t.Estado,
            t.Origen,
            t.FechaEmision,
            t.FechaVencimiento,
            t.DestinatarioNombre,
            t.DestinatarioEmail,
            t.Mensaje,
            t.CompraTarjetaRegaloId,
            t.CompradorUsuarioId);
    }
}
