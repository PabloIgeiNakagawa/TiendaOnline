using MercadoPago.Client;
using MercadoPago.Client.Payment;
using MercadoPago.Client.Preference;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Application.Common.Settings;

namespace TiendaOnline.Infrastructure.Services.MercadoPago
{
    public class MercadoPagoService : IPaymentService
    {
        private readonly MercadoPagoSettings _settings;
        private readonly IAppSettingsService _appSettingsService;
        private readonly ILogger<MercadoPagoService> _logger;

        public MercadoPagoService(IOptions<MercadoPagoSettings> options, IAppSettingsService appSettingsService, ILogger<MercadoPagoService> logger)
        {
            _settings = options.Value;
            _appSettingsService = appSettingsService;
            _logger = logger;
        }

        public async Task<string> GenerarPreferenciaPagoAsync(PedidoPagoDto pedidoDto, CancellationToken ct = default)
        {
            var client = new PreferenceClient();
            var notificationUrl = _settings.NotificationUrl;
            var successUrl = _settings.BackUrls.Success;
            var failureUrl = _settings.BackUrls.Failure;
            var pendingUrl = _settings.BackUrls.Pending;

            if (string.IsNullOrEmpty(successUrl))
                throw new InvalidOperationException("La URL de retorno (Success) no está configurada en MercadoPagoSettings");

            // El armado de ítems vive en un helper estático testeable y agrega el
            // ítem "Envío" cuando el pedido tiene costo de envío: la sumatoria de
            // la preferencia es subtotal + envío, el mismo total que valida
            // ConfirmarPagoAsync. Si se cobrara solo el subtotal, todo pago con
            // envío a domicilio caería en MontoNoCoincide.
            var request = new PreferenceRequest
            {
                Items = ArmarItemsDePreferencia(pedidoDto, _appSettingsService.GetValue(AppSettingsKeys.NombreDelSitio)),
                Payer = new PreferencePayerRequest { Email = pedidoDto.EmailUsuario },
                ExternalReference = pedidoDto.PedidoId.ToString(),
                NotificationUrl = notificationUrl,
                BackUrls = new PreferenceBackUrlsRequest
                {
                    Success = successUrl,
                    Failure = failureUrl,
                    // Los métodos que quedan pendientes (efectivo, transferencia)
                    // vuelven acá; con el valor vacío MP usa el default.
                    Pending = string.IsNullOrWhiteSpace(pendingUrl) ? null : pendingUrl
                },
                PaymentMethods = new PreferencePaymentMethodsRequest
                {
                    Installments = 12,
                },
                AutoReturn = "approved",
                Expires = true,
                ExpirationDateFrom = DateTime.Now,
                ExpirationDateTo = DateTime.Now.AddHours(24),
            };

            var preference = await client.CreateAsync(request, CrearRequestOptions(), ct);
            _logger.LogInformation("Preferencia de pago creada para pedido {PedidoId}", pedidoDto.PedidoId);
            return preference.InitPoint;
        }

        public async Task<string> GenerarPreferenciaCompraTarjetaRegaloAsync(CompraTarjetaRegaloPagoDto compra, CancellationToken ct = default)
        {
            var client = new PreferenceClient();
            var successUrl = _settings.BackUrls.Success;

            if (string.IsNullOrEmpty(successUrl))
                throw new InvalidOperationException("La URL de retorno (Success) no está configurada en MercadoPagoSettings");

            // Las back URLs de gift card viven en el mismo origen que las del
            // checkout: se derivan de la configurada, sin una clave nueva.
            var origen = new Uri(successUrl).GetLeftPart(UriPartial.Authority);

            var request = new PreferenceRequest
            {
                Items = new List<PreferenceItemRequest>
                {
                    new()
                    {
                        Title = "Tarjetas de regalo",
                        Description = compra.Descripcion,
                        Quantity = compra.Cantidad,
                        UnitPrice = compra.MontoUnitario,
                        CurrencyId = "ARS"
                    }
                },
                Payer = new PreferencePayerRequest { Email = compra.EmailUsuario },
                ExternalReference = $"GIFTCARD-{compra.CompraTarjetaRegaloId}",
                NotificationUrl = _settings.NotificationUrl,
                BackUrls = new PreferenceBackUrlsRequest
                {
                    Success = $"{origen}/gift-card/pago-exitoso",
                    Failure = $"{origen}/gift-card/pago-fallido"
                },
                PaymentMethods = new PreferencePaymentMethodsRequest
                {
                    Installments = 12,
                },
                AutoReturn = "approved",
                Expires = true,
                ExpirationDateFrom = DateTime.Now,
                ExpirationDateTo = DateTime.Now.AddHours(24),
            };

            var preference = await client.CreateAsync(request, CrearRequestOptions(), ct);
            _logger.LogInformation("Preferencia de pago creada para compra de gift cards {CompraId}", compra.CompraTarjetaRegaloId);
            return preference.InitPoint;
        }

        /// <summary>
        /// Ítems de la preferencia de pago: los productos del pedido con el
        /// snapshot de precio cobrado, más un ítem "Envío" por el costo real
        /// cuando el pedido es envío a domicilio. Estático y puro para testear
        /// el armado sin cliente de la SDK. Retiro local (envío 0) arma la
        /// lista de siempre, sin ítem extra.
        ///
        /// Con gift card aplicada la preferencia cobra UN solo ítem por el neto:
        /// MP no acepta ítems negativos y el desglose de la venta viaja en el
        /// evento contable, no en la preferencia.
        /// </summary>
        public static List<PreferenceItemRequest> ArmarItemsDePreferencia(PedidoPagoDto pedidoDto, string nombreSitio)
        {
            var subtotal = pedidoDto.Items.Sum(i => i.Cantidad * i.PrecioUnitario);
            var neto = subtotal + pedidoDto.CostoEnvio - pedidoDto.MontoConTarjetaRegalo;

            if (pedidoDto.MontoConTarjetaRegalo > 0m && neto > 0m)
            {
                return new List<PreferenceItemRequest>
                {
                    new()
                    {
                        Title = $"Pedido #{pedidoDto.PedidoId} - saldo a pagar",
                        Description = $"Saldo restante con tarjeta de regalo aplicada - {nombreSitio}",
                        Quantity = 1,
                        UnitPrice = neto,
                        CurrencyId = "ARS"
                    }
                };
            }

            var items = pedidoDto.Items.Select(i => new PreferenceItemRequest
            {
                Title = i.Nombre,
                Description = $"Compra en {nombreSitio} - {i.Nombre}",
                Quantity = i.Cantidad,
                UnitPrice = i.PrecioUnitario,
                CurrencyId = "ARS"
            }).ToList();

            if (pedidoDto.CostoEnvio > 0m)
            {
                items.Add(new PreferenceItemRequest
                {
                    Title = "Envío",
                    Description = $"Envío a domicilio - Pedido #{pedidoDto.PedidoId}",
                    Quantity = 1,
                    UnitPrice = pedidoDto.CostoEnvio,
                    CurrencyId = "ARS"
                });
            }

            return items;
        }

        public async Task<InfoPagoDto?> ObtenerDetallesPagoAsync(string paymentId, CancellationToken ct = default)
        {
            if (!long.TryParse(paymentId, out var pagoIdNumerico))
            {
                _logger.LogWarning("payment_id no numérico recibido al consultar MP: {PaymentId}", paymentId);
                return null;
            }

            try
            {
                var client = new PaymentClient();
                var payment = await client.GetAsync(pagoIdNumerico, CrearRequestOptions(), ct);

                if (payment == null || string.IsNullOrEmpty(payment.ExternalReference))
                    return null;

                var referencia = payment.ExternalReference;
                var pedidoId = 0;

                // GIFTCARD-{id} rutea a la compra de gift cards; el resto es un
                // pedido numérico (contrato de siempre).
                if (!referencia.StartsWith("GIFTCARD-", StringComparison.Ordinal)
                    && !int.TryParse(referencia, out pedidoId))
                {
                    _logger.LogWarning("El pago {PaymentId} de MP tiene external_reference desconocido: {ExternalReference}",
                        paymentId, referencia);
                    return null;
                }

                return new InfoPagoDto
                {
                    PedidoId = pedidoId,
                    MontoPagado = payment.TransactionAmount ?? 0,
                    Estado = payment.Status ?? string.Empty,
                    TransaccionId = payment.Id?.ToString() ?? string.Empty,
                    ExternalReference = referencia
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar la API de MP para el pago {PaymentId}", paymentId);
                return null;
            }
        }

        public bool ValidarFirma(string signatureHeader, string requestId, string resourceId, string topic)
        {
            try
            {
                // En desarrollo, permitir bypass de la firma si está configurado explícitamente
                if (_settings.BypassSignatureValidation)
                {
                    _logger.LogWarning("Validación de firma BYPASSEADA por configuración - solo debería estar habilitado en desarrollo");
                    return true;
                }

                var secret = _settings.WebhookSecret;
                if (string.IsNullOrEmpty(secret))
                {
                    _logger.LogError("WebhookSecret no está configurado en MercadoPagoSettings");
                    return false;
                }

                _logger.LogDebug("Validando firma - Header x-signature: {SignatureHeader}, ResourceId: {ResourceId}, RequestId: {RequestId}, Topic: {Topic}",
                    signatureHeader, resourceId, requestId, topic);

                if (string.IsNullOrEmpty(signatureHeader))
                {
                    _logger.LogWarning("Header x-signature está vacío o es nulo");
                    return false;
                }

                // Parsing robusto: extraer v1 y ts sin asumir orden específico
                // Formato esperado: v1=hash,ts=timestamp O ts=timestamp,v1=hash
                var v1Match = Regex.Match(signatureHeader, @"v1=([a-f0-9]+)", RegexOptions.IgnoreCase);
                var tsMatch = Regex.Match(signatureHeader, @"ts=(\d+)");

                if (!v1Match.Success || !tsMatch.Success)
                {
                    // El header crudo (incluye hash y timestamp) queda en Debug, no en Warning.
                    _logger.LogWarning("Formato de firma inválido: no se pudieron extraer v1 y/o ts del header x-signature");
                    return false;
                }

                var v1 = v1Match.Groups[1].Value.ToLower();
                var ts = tsMatch.Groups[1].Value;

                // Armamos el manifiesto según la documentación de MP
                // template: id:[resourceId];request-id:[requestId];ts:[ts];
                var manifest = $"id:{resourceId};request-id:{requestId};ts:{ts};";

                // El manifiesto y los valores crudos valen para reproducir una firma, van en Debug.
                _logger.LogDebug("Manifiesto generado: {Manifest}", manifest);

                // Generamos el hash HMAC-SHA256
                using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                {
                    var hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(manifest));

                    // Comparación en tiempo constante: la igualdad directa corta en el
                    // primer byte distinto y la latencia de la respuesta podría delatar
                    // los bytes correctos de la firma. El largo se evalúa primero porque
                    // el regex admite hex de cualquier longitud y Convert lanzaría con
                    // una longitud impar.
                    var isValid = v1.Length == 64
                        && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(v1), hashBytes);

                    if (isValid)
                    {
                        _logger.LogDebug("Firma de webhook validada correctamente");
                    }
                    else
                    {
                        // Sin hashes en el mensaje de Warning: el hash calculado es material para
                        // validar intentos de forjar la firma contra el secret.
                        _logger.LogWarning("Firma de webhook NO coincide para el recurso {ResourceId} (ts: {Ts})", resourceId, ts);
                    }

                    return isValid;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al validar la firma del webhook");
                return false;
            }
        }

        /// <summary>
        /// Token por request: el SDK ya no guarda un access token estático global,
        /// que dos instancias con tokens distintos podían pisarse entre sí.
        /// </summary>
        private RequestOptions CrearRequestOptions()
        {
            if (string.IsNullOrWhiteSpace(_settings.AccessToken))
                throw new InvalidOperationException("MercadoPago:AccessToken no está configurado.");

            return new RequestOptions { AccessToken = _settings.AccessToken };
        }
    }
}