using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TiendaOnline.Application.Common.Settings;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.Infrastructure.Services.Outbox
{
    /// <summary>
    /// Job de publicación del outbox: empuja los eventos pendientes al endpoint de
    /// Tesorería. Un fallo de red o una respuesta no exitosa dejan el evento
    /// pendiente con su error para el próximo minuto; el consumidor es idempotente
    /// por EventoId, así que reenviar un evento ya aplicado no duplica plata.
    /// Un HTTP 400 (evento inválido o tipo desconocido) es un rechazo permanente:
    /// tras <see cref="IntentosMaximosAntesDeDescartar"/> intentos deja de
    /// reintentarse para no ocupar el lote de cada corrida para siempre; un 5xx
    /// o una caída de red se siguen reintentando sin tope.
    /// </summary>
    public class OutboxPublisherService : IOutboxPublisherService
    {
        public const int LoteMaximo = 50;
        public const int IntentosMaximosAntesDeDescartar = 5;

        /// <summary>
        /// Marca del error para distinguir el rechazo permanente (400) del
        /// transitorio (5xx, red): el filtro de la consulta la usa tal cual.
        /// </summary>
        public const string MarcaDeRechazoPermanente = "HTTP 400";

        private readonly TiendaContext _context;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly TesoreriaSettings _settings;
        private readonly ILogger<OutboxPublisherService> _logger;

        public OutboxPublisherService(
            TiendaContext context,
            IHttpClientFactory httpClientFactory,
            IOptions<TesoreriaSettings> settings,
            ILogger<OutboxPublisherService> logger)
        {
            _context = context;
            _httpClientFactory = httpClientFactory;
            _settings = settings.Value;
            _logger = logger;
        }

        // Una corrida por vez: si la anterior sigue viva (p. ej. Tesorería lenta),
        // la nueva espera el lock hasta 60 s en vez de duplicar los POST.
        [DisableConcurrentExecution(timeoutInSeconds: 60)]
        public async Task PublicarPendientesAsync(CancellationToken ct = default)
        {
            // Sin destino configurado no hay a dónde empujar: los eventos quedan
            // seguros en la tabla y se publican cuando el entorno tenga la URL.
            if (string.IsNullOrWhiteSpace(_settings.BaseUrl))
            {
                _logger.LogDebug("Tesoreria:BaseUrl no está configurada: el outbox queda pendiente.");
                return;
            }

            // Destino sin clave: todos los POST serían 401 y no hay evento que
            // arregle una configuración incompleta. Mejor no tocar la tabla y
            // dejar el error visible hasta que el entorno complete la clave.
            if (string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                _logger.LogError(
                    "Tesoreria:BaseUrl está configurada pero Tesoreria:ApiKey está vacía: " +
                    "el outbox no se publica y los eventos quedan pendientes.");
                return;
            }

            // Primero los eventos nuevos (0 intentos); los que vienen fallando no
            // ocupan el lote antes que plata recién cobrada. Los rechazos
            // permanentes (400 tras el cap) se excluyen: reintentarlos para
            // siempre no cambia la respuesta y solo gasta el cupo de la corrida.
            var pendientes = await _context.EventosOutbox
                .Where(e => e.PublicadoEn == null)
                .Where(e => e.Intentos < IntentosMaximosAntesDeDescartar
                    || e.UltimoError == null
                    || !e.UltimoError.StartsWith(MarcaDeRechazoPermanente))
                .OrderBy(e => e.Intentos)
                .ThenBy(e => e.EventoOutboxId)
                .Take(LoteMaximo)
                .ToListAsync(ct);

            if (pendientes.Count == 0) return;

            var cliente = _httpClientFactory.CreateClient("Tesoreria");
            cliente.DefaultRequestHeaders.Add("X-Api-Key", _settings.ApiKey);
            var url = $"{_settings.BaseUrl.TrimEnd('/')}/api/eventos";

            foreach (var evento in pendientes)
            {
                try
                {
                    var payload = JsonSerializer.Deserialize<JsonElement>(evento.Payload);
                    using var respuesta = await cliente.PostAsJsonAsync(url, new
                    {
                        eventoId = evento.EventoId,
                        tipo = evento.Tipo,
                        ocurridoEn = evento.OcurridoEn,
                        payload
                    }, ct);

                    if (respuesta.IsSuccessStatusCode)
                    {
                        evento.PublicadoEn = DateTime.Now;
                        evento.UltimoError = null;
                        continue;
                    }

                    var detalle = await respuesta.Content.ReadAsStringAsync(ct);
                    evento.Intentos++;
                    evento.UltimoError = Recortar($"HTTP {(int)respuesta.StatusCode}: {detalle}");
                    _logger.LogWarning(
                        "Tesorería rechazó el evento {EventoId} ({Tipo}): HTTP {Status}. Reintento {Intento}.",
                        evento.EventoId, evento.Tipo, (int)respuesta.StatusCode, evento.Intentos);

                    // Último intento del rechazo permanente: se avisa una sola vez
                    // con el detalle para que la anomalía quede en el archivo de log
                    // aunque la fila ya no se vuelva a consultar.
                    if (respuesta.StatusCode == HttpStatusCode.BadRequest
                        && evento.Intentos >= IntentosMaximosAntesDeDescartar)
                    {
                        _logger.LogError(
                            "El evento {EventoId} ({Tipo}) acumuló {Intentos} rechazos HTTP 400: " +
                            "queda descartado del reintento. Último detalle: {Error}",
                            evento.EventoId, evento.Tipo, evento.Intentos, evento.UltimoError);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    evento.Intentos++;
                    evento.UltimoError = Recortar(ex.Message);
                    _logger.LogWarning(ex,
                        "No se pudo publicar el evento {EventoId} ({Tipo}). Reintento {Intento}.",
                        evento.EventoId, evento.Tipo, evento.Intentos);
                }
            }

            await _context.SaveChangesAsync(ct);

            var publicados = pendientes.Count(e => e.PublicadoEn != null);
            _logger.LogInformation(
                "Outbox Tesorería: {Publicados}/{Total} eventos publicados en esta corrida.",
                publicados, pendientes.Count);
        }

        private static string Recortar(string valor)
            => valor.Length <= EventoOutbox.LargoMaximoError ? valor : valor[..EventoOutbox.LargoMaximoError];
    }
}
