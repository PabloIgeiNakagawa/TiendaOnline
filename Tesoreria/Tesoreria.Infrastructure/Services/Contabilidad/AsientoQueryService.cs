using Microsoft.EntityFrameworkCore;
using Tesoreria.Application.Contabilidad;
using Tesoreria.Infrastructure.Persistence;

namespace Tesoreria.Infrastructure.Services.Contabilidad
{
    /// <summary>
    /// Consultas de solo lectura del libro mayor. Las sumas de dinero se hacen
    /// en memoria después del fetch (misma regla que la tienda): el proveedor de
    /// SQLite no agrega decimal y SQL Server redondearía distinto según el plan.
    /// </summary>
    public class AsientoQueryService : IAsientoQueryService
    {
        private const int MaximoAsientosListado = 200;

        private readonly TesoreriaContext _context;

        public AsientoQueryService(TesoreriaContext context) => _context = context;

        public async Task<List<AsientoResumenDto>> ObtenerAsientosAsync(
            int? cuentaId = null,
            DateTime? desde = null,
            DateTime? hasta = null,
            CancellationToken ct = default)
        {
            var query = _context.Asientos.AsNoTracking().AsQueryable();

            if (cuentaId is int id)
                query = query.Where(a => a.Lineas.Any(l => l.CuentaId == id));

            if (desde is DateTime d)
                query = query.Where(a => a.Fecha >= d);

            if (hasta is DateTime h)
            {
                // El binding de query string entrega medianoche cuando la fecha
                // viene sin hora: en ese caso 'hasta' incluye el día completo.
                // Con hora explícita, el límite es literal.
                query = h.TimeOfDay == TimeSpan.Zero
                    ? query.Where(a => a.Fecha < h.AddDays(1))
                    : query.Where(a => a.Fecha <= h);
            }

            var asientos = await query
                .Include(a => a.Lineas)
                .OrderByDescending(a => a.AsientoId)
                .Take(MaximoAsientosListado)
                .ToListAsync(ct);

            return asientos
                .Select(a => new AsientoResumenDto(
                    a.AsientoId,
                    a.Fecha,
                    a.Descripcion,
                    a.Origen.ToString(),
                    a.Lineas.Sum(l => l.Debe),
                    a.Lineas.Count))
                .ToList();
        }

        public async Task<AsientoDetalleDto?> ObtenerAsientoAsync(int asientoId, CancellationToken ct = default)
        {
            var asiento = await _context.Asientos.AsNoTracking()
                .Include(a => a.Lineas)
                    .ThenInclude(l => l.Cuenta)
                .FirstOrDefaultAsync(a => a.AsientoId == asientoId, ct);

            if (asiento is null) return null;

            var lineas = asiento.Lineas
                .OrderBy(l => l.LineaAsientoId)
                .Select(l => new LineaAsientoDto(
                    l.CuentaId,
                    l.Cuenta.Codigo,
                    l.Cuenta.Nombre,
                    l.Debe,
                    l.Haber))
                .ToList();

            return new AsientoDetalleDto(
                asiento.AsientoId,
                asiento.Fecha,
                asiento.Descripcion,
                asiento.Origen.ToString(),
                asiento.ReferenciaExterna,
                asiento.CreadoPor,
                lineas,
                lineas.Sum(l => l.Debe),
                lineas.Sum(l => l.Haber));
        }

        public async Task<BalanceDto> ObtenerBalanceAsync(CancellationToken ct = default)
        {
            var cuentas = await _context.Cuentas.AsNoTracking()
                .OrderBy(c => c.Codigo)
                .ToListAsync(ct);

            var lineas = await _context.LineasAsiento.AsNoTracking()
                .Select(l => new { l.CuentaId, l.Debe, l.Haber })
                .ToListAsync(ct);

            var porCuenta = lineas
                .GroupBy(l => l.CuentaId)
                .ToDictionary(
                    g => g.Key,
                    g => (Debe: g.Sum(l => l.Debe), Haber: g.Sum(l => l.Haber)));

            var saldos = new List<SaldoCuentaDto>(cuentas.Count);

            foreach (var cuenta in cuentas)
            {
                var (debe, haber) = porCuenta.TryGetValue(cuenta.CuentaId, out var totales)
                    ? totales
                    : (0m, 0m);

                var saldo = cuenta.EsDeudora ? debe - haber : haber - debe;

                saldos.Add(new SaldoCuentaDto(
                    cuenta.Codigo,
                    cuenta.Nombre,
                    cuenta.Tipo.ToString(),
                    debe,
                    haber,
                    saldo));
            }

            return new BalanceDto(
                saldos,
                saldos.Sum(s => s.Debe),
                saldos.Sum(s => s.Haber));
        }
    }
}
