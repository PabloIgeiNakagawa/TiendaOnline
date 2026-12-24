using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;

#if DEBUG
using Microsoft.AspNetCore.Hosting;
#endif

namespace TiendaOnline.Features.Pagos
{
    [ApiController]
    [Route("api/pagos")]
    public class PagosWebhookController : ControllerBase
    {
        private const string PrefijoGiftCard = "GIFTCARD-";

        private readonly IPaymentService _paymentService;
        private readonly ILogger<PagosWebhookController> _logger;
        private readonly IConfirmacionPagoService _confirmacionPagoService;
        private readonly ICompraTarjetaRegaloService _compraTarjetaRegaloService;
#if DEBUG
        private readonly IWebHostEnvironment _environment;

        public PagosWebhookController(
            IPaymentService paymentService,
            ILogger<PagosWebhookController> logger,
            IConfirmacionPagoService confirmacionPagoService,
            ICompraTarjetaRegaloService compraTarjetaRegaloService,
            IWebHostEnvironment environment)
        {
            _paymentService = paymentService;
            _logger = logger;
            _confirmacionPagoService = confirmacionPagoService;
            _compraTarjetaRegaloService = compraTarjetaRegaloService;
            _environment = environment;
        }
#else
        public PagosWebhookController(
            IPaymentService paymentService,
            ILogger<PagosWebhookController> logger,
            IConfirmacionPagoService confirmacionPagoService,
            ICompraTarjetaRegaloService compraTarjetaRegaloService)
        {
            _paymentService = paymentService;
            _logger = logger;
            _confirmacionPagoService = confirmacionPagoService;
            _compraTarjetaRegaloService = compraTarjetaRegaloService;
        }
#endif

        [HttpPost("mercadopago")]
        [AllowAnonymous]
        public async Task<IActionResult> MercadoPagoWebhook([FromQuery] string? topic, [FromQuery(Name = "id")] string? resourceId, [FromBody] MercadoPagoWebhookDto? body)
        {
            // La petición cruda (payload, headers, firma) se registra en Debug:
            // vale para reproducir un webhook de MP, no es contenido de Info y de Info expone datos de terceros.
            _logger.LogDebug("Webhook MP crudo - topic: {Topic}, id: {ResourceId}, x-signature: {Signature}, x-request-id: {RequestId}, body: {Body}",
                topic, resourceId,
                Request.Headers["x-signature"].ToString(),
                Request.Headers["x-request-id"].ToString(),
                body != null ? JsonSerializer.Serialize(body) : "null");

            var finalId = resourceId ?? body?.Data?.Id;

            var finalType = topic ?? body?.Type;

            _logger.LogInformation("Notificación de MP recibida - Tipo: {Type}, ResourceId: {Id}", finalType, finalId);

            var signature = Request.Headers["x-signature"].ToString();
            var requestId = Request.Headers["x-request-id"].ToString();

            if (!_paymentService.ValidarFirma(signature, requestId, finalId ?? string.Empty, finalType ?? string.Empty))
            {
                _logger.LogWarning("Firma de webhook inválida - Rechazando petición para el recurso {Id}", finalId);
                return Unauthorized();
            }

            if (string.IsNullOrEmpty(finalId))
            {
                _logger.LogWarning("Se recibió una notificación de MP sin ID de recurso.");
                return Ok();
            }

            if (finalType == "payment" || string.IsNullOrEmpty(finalType))
            {
                var infoPago = await _paymentService.ObtenerDetallesPagoAsync(finalId, HttpContext.RequestAborted);

                if (infoPago != null)
                {
                    if (infoPago.ExternalReference.StartsWith(PrefijoGiftCard, StringComparison.Ordinal))
                    {
                        await ProcesarPagoCompraTarjetaRegaloAsync(infoPago, finalId);
                    }
                    else
                    {
                        // Delegamos todo el procesamiento al servicio, que ya maneja los estados:
                        // approved, rejected, cancelled, refunded, etc.
                        var procesado = await _confirmacionPagoService.ConfirmarPagoAsync(infoPago, HttpContext.RequestAborted);
                        if (procesado.Confirmado)
                        {
                            _logger.LogInformation("Webhook efectivo para Pago {Id} con estado {Estado}. Motivo: {Motivo}.", finalId, infoPago.Estado, procesado.Motivo);
                        }
                        else
                        {
                            _logger.LogWarning("Webhook sin efecto para Pago {Id} con estado {Estado}. Motivo: {Motivo}.", finalId, infoPago.Estado, procesado.Motivo);
                        }
                    }
                }
            }

            // SIEMPRE responder 200 a MP para evitar reintentos infinitos
            return Ok();
        }

        // Compra de tarjetas de regalo: el external_reference viaja como
        // GIFTCARD-{id}. Solo el pago aprobado emite las tarjetas; un rechazo
        // deja la compra Pendiente (el cliente puede reintentar) hasta que el
        // job la vence a las 24 h.
        private async Task ProcesarPagoCompraTarjetaRegaloAsync(InfoPagoDto infoPago, string paymentId)
        {
            var idTexto = infoPago.ExternalReference[PrefijoGiftCard.Length..];
            if (!int.TryParse(idTexto, out var compraId))
            {
                _logger.LogWarning("Pago {Id} de MP con external_reference de gift card inválido: {Referencia}",
                    paymentId, infoPago.ExternalReference);
                return;
            }

            var estado = infoPago.Estado?.Trim().ToLowerInvariant();
            if (estado != "approved")
            {
                _logger.LogInformation("Pago {Id} de compra de gift card {CompraId} en estado {Estado}: sin acción.",
                    paymentId, compraId, infoPago.Estado);
                return;
            }

            var confirmada = await _compraTarjetaRegaloService.ConfirmarPagoAsync(
                compraId, infoPago.MontoPagado, infoPago.TransaccionId, HttpContext.RequestAborted);

            if (confirmada)
                _logger.LogInformation("Pago aprobado aplicado a la compra de gift card {CompraId}.", compraId);
            else
                _logger.LogWarning("El pago {Id} no pudo aplicarse a la compra de gift card {CompraId} (monto o estado).",
                    paymentId, compraId);
        }

        // ============================================================================
        // ENDPOINT DE DIAGNÓSTICO - SOLO PARA DESARROLLO
        // Usar para ver headers exactos que envía MercadoPago sin validación de firma
        // ELIMINAR o deshabilitar en producción
        // ============================================================================
#if DEBUG
        [HttpPost("debug")]
        [HttpGet("debug")]
        [AllowAnonymous]
        [Obsolete("Endpoint de diagnóstico - solo para desarrollo. Eliminar en producción.")]
        public IActionResult DebugWebhook([FromQuery] string? topic, [FromQuery(Name = "id")] string? resourceId, [FromBody] object? body)
        {
            if (!_environment.IsDevelopment())
            {
                return NotFound();
            }

            _logger.LogWarning("=== ENDPOINT DE DIAGNÓSTICO - Webhook recibido ===");
            _logger.LogWarning("Method: {Method}, Path: {Path}", Request.Method, Request.Path);
            _logger.LogWarning("Query - topic: {Topic}, id: {ResourceId}", topic, resourceId);
            _logger.LogWarning("All Headers: {@Headers}", Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString()));
            _logger.LogWarning("Body: {Body}", body != null ? JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true }) : "null");

            var response = new
            {
                message = "Endpoint de diagnóstico - Solo desarrollo",
                timestamp = DateTime.Now,
                receivedData = new
                {
                    method = Request.Method,
                    path = Request.Path,
                    query = new { topic, resourceId },
                    headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString()),
                    hasBody = body != null
                }
            };

            return Ok(response);
        }
#endif
    }
}
