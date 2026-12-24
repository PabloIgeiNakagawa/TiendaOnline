using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Envios;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Envios
{
    public class EnvioCommandService : IEnvioCommandService
    {
        private readonly TiendaContext _context;
        private readonly IAppSettingsService _appSettings;
        private readonly ILogger<EnvioCommandService> _logger;

        public EnvioCommandService(TiendaContext context, IAppSettingsService appSettings, ILogger<EnvioCommandService> logger)
        {
            _context = context;
            _appSettings = appSettings;
            _logger = logger;
        }

        public async Task GuardarZonaAsync(int zonaEnvioId, decimal costo, bool activa, CancellationToken ct = default)
        {
            if (costo < 0)
                throw new EnvioNoValidoException("El costo de envío no puede ser negativo.");

            var zona = await _context.ZonasEnvio
                .FirstOrDefaultAsync(z => z.ZonaEnvioId == zonaEnvioId, ct);

            if (zona == null)
                throw new EnvioNoValidoException("No se encontró la zona de envío.");

            zona.Costo = costo;
            zona.Activa = activa;
            await _context.SaveChangesAsync(ct);

            _logger.LogInformation("Zona de envío {ZonaEnvioId} guardada: {Provincia} → {Costo} (Activa: {Activa})",
                zona.ZonaEnvioId, zona.Provincia, zona.Costo, zona.Activa);
        }

        public async Task GuardarEnvioGratisDesdeAsync(decimal monto, CancellationToken ct = default)
        {
            if (monto < 0)
                throw new EnvioNoValidoException("El monto para envío gratis no puede ser negativo.");

            var setting = await _context.AppSettings
                .FirstOrDefaultAsync(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde, ct);

            if (setting == null)
            {
                // Upsert defensivo: en producción la fila la siembra DbInitializer al bootear.
                setting = new AppSetting
                {
                    Key = AppSettingsKeys.EnviosEnvioGratisDesde,
                    Group = "Envios",
                    IsSensitive = false,
                    Description = "Subtotal mínimo de productos para envío gratis a domicilio (0 = deshabilitado).",
                    Type = "number"
                };
                _context.AppSettings.Add(setting);
            }

            setting.Value = monto.ToString("0.##", CultureInfo.InvariantCulture);
            await _context.SaveChangesAsync(ct);

            // AppSettingsService cachea el diccionario 24 h: sin refrescar, el checkout
            // seguiría cotizando con el umbral anterior hasta el próximo reinicio.
            await _appSettings.RefreshCache();

            _logger.LogInformation("Umbral de envío gratis guardado: {Monto}", monto);
        }
    }
}
