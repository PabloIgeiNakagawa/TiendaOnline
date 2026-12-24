using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Envios;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Envios
{
    public class EnvioQueryService : IEnvioQueryService
    {
        private readonly TiendaContext _context;
        private readonly IAppSettingsService _appSettings;
        private readonly ILogger<EnvioQueryService> _logger;

        public EnvioQueryService(TiendaContext context, IAppSettingsService appSettings, ILogger<EnvioQueryService> logger)
        {
            _context = context;
            _appSettings = appSettings;
            _logger = logger;
        }

        public async Task<CotizacionEnvioDto> CotizarEnvioAsync(string? provincia, decimal subtotal = 0m, CancellationToken ct = default)
        {
            var umbralEnvioGratis = LeerEnvioGratisDesde();
            var subtotalValido = Math.Max(0m, subtotal);

            var zonas = await _context.ZonasEnvio
                .AsNoTracking()
                .ToListAsync(ct);

            // Match en memoria: la tabla es chica (24 filas) y así el criterio es
            // insensible a mayúsculas/espacios igual en SQL Server y en los tests de SQLite.
            var zona = zonas.FirstOrDefault(z =>
                string.Equals(z.Provincia?.Trim(), provincia?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (zona == null && !string.IsNullOrWhiteSpace(provincia))
            {
                // Provincia fuera de la tabla (seed incompleto o cadena inesperada):
                // cotizamos al costo inicial en vez de frenar la compra; el Warning deja
                // el rastro para cargar la fila que falta.
                _logger.LogWarning("Zona de envío inexistente para la provincia {Provincia}. Se usa el costo inicial por defecto.", provincia);
            }

            var costoBase = zona?.Costo ?? DbInitializer.CostoEnvioInicial;
            var permitida = zona?.Activa ?? true;

            // El umbral solo aplica a zonas habilitadas: una provincia bloqueada en el
            // panel sigue sin poder despacharse aunque el subtotal supere el umbral.
            var envioGratis = permitida
                && (costoBase == 0m || (umbralEnvioGratis > 0m && subtotalValido >= umbralEnvioGratis));

            return new CotizacionEnvioDto(
                Costo: envioGratis ? 0m : costoBase,
                Permitida: permitida,
                EsCostoDefecto: zona == null,
                EnvioGratis: envioGratis,
                EnvioGratisDesde: umbralEnvioGratis);
        }

        public Task<decimal> ObtenerEnvioGratisDesdeAsync() => Task.FromResult(LeerEnvioGratisDesde());

        public async Task<List<ZonaEnvioDto>> ObtenerZonasAsync(CancellationToken ct = default)
        {
            return await _context.ZonasEnvio
                .AsNoTracking()
                .OrderBy(z => z.Provincia)
                .Select(z => new ZonaEnvioDto(z.ZonaEnvioId, z.Provincia, z.Costo, z.Activa))
                .ToListAsync(ct);
        }

        private decimal LeerEnvioGratisDesde()
        {
            var valor = _appSettings.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, "0");
            return decimal.TryParse(valor?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) && monto > 0m
                ? monto
                : 0m;
        }
    }
}
