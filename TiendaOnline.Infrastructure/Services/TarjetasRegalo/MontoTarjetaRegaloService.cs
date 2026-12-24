using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.TarjetasRegalo
{
    public class MontoTarjetaRegaloService : IMontoTarjetaRegaloService
    {
        private readonly TiendaContext _context;

        public MontoTarjetaRegaloService(TiendaContext context)
        {
            _context = context;
        }

        public async Task<List<MontoTarjetaRegaloDto>> ObtenerTodosAsync(CancellationToken ct = default)
            => await _context.MontosTarjetaRegalo
                .AsNoTracking()
                .OrderBy(m => m.Orden)
                .ThenBy(m => m.Monto)
                .Select(m => new MontoTarjetaRegaloDto(m.MontoTarjetaRegaloId, m.Monto, m.Activo, m.Orden))
                .ToListAsync(ct);

        public async Task<List<MontoTarjetaRegaloDto>> ObtenerActivosAsync(CancellationToken ct = default)
            => await _context.MontosTarjetaRegalo
                .AsNoTracking()
                .Where(m => m.Activo)
                .OrderBy(m => m.Orden)
                .ThenBy(m => m.Monto)
                .Select(m => new MontoTarjetaRegaloDto(m.MontoTarjetaRegaloId, m.Monto, m.Activo, m.Orden))
                .ToListAsync(ct);

        public async Task<int> CrearAsync(CrearMontoTarjetaRegaloDto dto, CancellationToken ct = default)
        {
            ValidarMonto(dto.Monto, dto.Orden);

            if (await _context.MontosTarjetaRegalo.AnyAsync(m => m.Monto == dto.Monto, ct))
                throw new TarjetaRegaloNoValidaException("Ya existe una denominación con ese monto.");

            var monto = new Domain.Entities.MontoTarjetaRegalo
            {
                Monto = dto.Monto,
                Orden = dto.Orden,
                Activo = true
            };

            _context.MontosTarjetaRegalo.Add(monto);
            await _context.SaveChangesAsync(ct);
            return monto.MontoTarjetaRegaloId;
        }

        public async Task EditarAsync(int montoTarjetaRegaloId, EditarMontoTarjetaRegaloDto dto, CancellationToken ct = default)
        {
            ValidarMonto(dto.Monto, dto.Orden);

            var monto = await _context.MontosTarjetaRegalo.FirstOrDefaultAsync(m => m.MontoTarjetaRegaloId == montoTarjetaRegaloId, ct)
                ?? throw new TarjetaRegaloNoValidaException("La denominación no existe.");

            if (await _context.MontosTarjetaRegalo.AnyAsync(m => m.Monto == dto.Monto && m.MontoTarjetaRegaloId != montoTarjetaRegaloId, ct))
                throw new TarjetaRegaloNoValidaException("Ya existe una denominación con ese monto.");

            monto.Monto = dto.Monto;
            monto.Activo = dto.Activo;
            monto.Orden = dto.Orden;
            await _context.SaveChangesAsync(ct);
        }

        private static void ValidarMonto(decimal monto, int orden)
        {
            if (monto <= 0)
                throw new TarjetaRegaloNoValidaException("El monto debe ser mayor a cero.");
            if (monto != decimal.Round(monto, 2))
                throw new TarjetaRegaloNoValidaException("El monto admite como máximo dos decimales.");
            if (orden < 0)
                throw new TarjetaRegaloNoValidaException("El orden no puede ser negativo.");
        }
    }
}
