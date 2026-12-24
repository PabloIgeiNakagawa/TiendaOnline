using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.TarjetasRegalo
{
    /// <summary>
    /// Compra online y consulta de tarjetas de regalo. La compra no es un pedido
    /// de catálogo: crea una <see cref="CompraTarjetaRegalo"/> que, al acreditarse,
    /// emite las tarjetas y las manda por email al destinatario.
    /// </summary>
    [Route("gift-card")]
    public class TarjetasRegaloController : Controller
    {
        private const string PrefijoGiftCard = "GIFTCARD-";
        private const int TamanoMaximoComprobante = 5 * 1024 * 1024; // 5 MB
        private static readonly string[] ExtensionesValidas = [".jpg", ".jpeg", ".png", ".pdf"];

        private readonly IMontoTarjetaRegaloService _montoTarjetaRegaloService;
        private readonly ICompraTarjetaRegaloService _compraTarjetaRegaloService;
        private readonly ICompraTarjetaRegaloQueryService _compraTarjetaRegaloQueryService;
        private readonly ITarjetaRegaloQueryService _tarjetaRegaloQueryService;
        private readonly IPaymentService _paymentService;
        private readonly IImagenService _imagenService;
        private readonly ILogger<TarjetasRegaloController> _logger;

        public TarjetasRegaloController(
            IMontoTarjetaRegaloService montoTarjetaRegaloService,
            ICompraTarjetaRegaloService compraTarjetaRegaloService,
            ICompraTarjetaRegaloQueryService compraTarjetaRegaloQueryService,
            ITarjetaRegaloQueryService tarjetaRegaloQueryService,
            IPaymentService paymentService,
            IImagenService imagenService,
            ILogger<TarjetasRegaloController> logger)
        {
            _montoTarjetaRegaloService = montoTarjetaRegaloService;
            _compraTarjetaRegaloService = compraTarjetaRegaloService;
            _compraTarjetaRegaloQueryService = compraTarjetaRegaloQueryService;
            _tarjetaRegaloQueryService = tarjetaRegaloQueryService;
            _paymentService = paymentService;
            _imagenService = imagenService;
            _logger = logger;
        }

        [AllowAnonymous]
        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            var viewModel = new TarjetasRegaloIndexViewModel
            {
                Montos = await _montoTarjetaRegaloService.ObtenerActivosAsync(HttpContext.RequestAborted),
                Autenticado = User.Identity?.IsAuthenticated == true
            };

            return View(viewModel);
        }

        [Authorize]
        [HttpPost("comprar")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("tarjeta-regalo-compra")]
        public async Task<IActionResult> Comprar(TarjetasRegaloIndexViewModel model)
        {
            if (!ModelState.IsValid)
            {
                model.Montos = await _montoTarjetaRegaloService.ObtenerActivosAsync(HttpContext.RequestAborted);
                model.Autenticado = true;
                return View("Index", model);
            }

            var usuarioId = ObtenerUsuarioId();
            try
            {
                var pago = await _compraTarjetaRegaloService.CrearCompraAsync(
                    new CrearCompraTarjetaRegaloDto(
                        model.MontoTarjetaRegaloId,
                        model.Cantidad,
                        model.DestinatarioNombre.Trim(),
                        model.DestinatarioEmail.Trim(),
                        model.Mensaje,
                        model.MetodoPagoId),
                    usuarioId,
                    HttpContext.RequestAborted);

                if (model.MetodoPagoId == MetodoPago.MercadoPago)
                {
                    var urlPago = await _paymentService.GenerarPreferenciaCompraTarjetaRegaloAsync(pago, HttpContext.RequestAborted);
                    return Redirect(urlPago);
                }

                TempData.SetMensajeExito("Compra registrada. Transferí el total y subí el comprobante.");
                return RedirectToAction(nameof(Instrucciones), new { id = pago.CompraTarjetaRegaloId });
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "Compra de gift card rechazada (usuario {UsuarioId}): {Motivo}", usuarioId, ex.Message);
                ModelState.AddModelError(string.Empty, ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falló el inicio de compra de gift card (usuario {UsuarioId})", usuarioId);
                ModelState.AddModelError(string.Empty, "No pudimos iniciar la compra. Intentá de nuevo en unos minutos.");
            }

            model.Montos = await _montoTarjetaRegaloService.ObtenerActivosAsync(HttpContext.RequestAborted);
            model.Autenticado = true;
            return View("Index", model);
        }

        [Authorize]
        [HttpGet("instrucciones/{id:int}")]
        public async Task<IActionResult> Instrucciones(int id)
        {
            var usuarioId = ObtenerUsuarioId();
            var dto = await _compraTarjetaRegaloQueryService.ObtenerInstruccionesAsync(id, usuarioId, HttpContext.RequestAborted);
            if (dto == null)
                return NotFound();

            var compra = await _compraTarjetaRegaloQueryService.ObtenerPorIdAsync(id, HttpContext.RequestAborted);
            if (compra == null)
                return NotFound();

            var vencida = compra.Estado == EstadoCompraTarjetaRegalo.Pendiente
                && compra.FechaCompra.Add(CompraTarjetaRegalo.TiempoMaximoPagoPendiente) <= DateTime.Now;

            var viewModel = new InstruccionesCompraTarjetaRegaloViewModel
            {
                CompraId = compra.CompraTarjetaRegaloId,
                Total = compra.Total,
                MontoUnitario = compra.MontoUnitario,
                Cantidad = compra.Cantidad,
                Cbu = dto.Cbu,
                Alias = dto.Alias,
                Titular = dto.Titular,
                ComprobanteUrl = compra.ComprobanteUrl,
                Vencida = vencida,
                PuedeSubirComprobante = compra.Estado == EstadoCompraTarjetaRegalo.Pendiente
                    && compra.ComprobanteUrl == null
                    && !vencida
            };

            return View(viewModel);
        }

        [Authorize]
        [HttpPost("comprobante/{id:int}")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("subir-comprobante")]
        public async Task<IActionResult> SubirComprobante(int id, IFormFile archivo)
        {
            var usuarioId = ObtenerUsuarioId();
            var compra = await _compraTarjetaRegaloQueryService.ObtenerPorIdAsync(id, HttpContext.RequestAborted);
            if (compra == null || compra.UsuarioId != usuarioId)
                return NotFound();

            if (compra.Estado != EstadoCompraTarjetaRegalo.Pendiente
                || compra.MetodoPago != MetodoPago.Transferencia
                || !string.IsNullOrEmpty(compra.ComprobanteUrl))
            {
                TempData.SetMensajeError("La compra ya no admite un comprobante nuevo.");
                return RedirectToAction(nameof(Instrucciones), new { id });
            }

            if (archivo == null || archivo.Length == 0)
            {
                TempData.SetMensajeError("Adjuntá el comprobante para poder verificarlo.");
                return RedirectToAction(nameof(Instrucciones), new { id });
            }

            var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
            if (!ExtensionesValidas.Contains(extension))
            {
                TempData.SetMensajeError("Formato no admitido. Usá JPG, PNG o PDF.");
                return RedirectToAction(nameof(Instrucciones), new { id });
            }

            if (archivo.Length > TamanoMaximoComprobante)
            {
                TempData.SetMensajeError("El archivo supera el máximo de 5 MB.");
                return RedirectToAction(nameof(Instrucciones), new { id });
            }

            try
            {
                await using var stream = archivo.OpenReadStream();
                var url = await _imagenService.SubirComprobanteAsync(
                    stream, $"GiftCard-Compra-{id:D6}{extension}", HttpContext.RequestAborted);

                if (string.IsNullOrEmpty(url))
                    throw new TarjetaRegaloNoValidaException("No se pudo subir el comprobante. Verificá el archivo e intentá de nuevo.");

                await _compraTarjetaRegaloService.AdjuntarComprobanteAsync(id, usuarioId, url, HttpContext.RequestAborted);
                _logger.LogInformation("Comprobante subido para la compra de gift card {CompraId}", id);
                TempData.SetMensajeExito("Comprobante recibido. Te enviamos las tarjetas por email cuando verifiquemos el pago.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo registrar el comprobante de la compra de gift card {CompraId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falló la subida del comprobante de la compra de gift card {CompraId}", id);
                TempData.SetMensajeError("No pudimos subir el comprobante. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Instrucciones), new { id });
        }

        [Authorize]
        [HttpGet("pago-exitoso")]
        public async Task<IActionResult> PagoExitoso([FromQuery] string? payment_id, [FromQuery] string? external_reference)
        {
            var usuarioId = ObtenerUsuarioId();
            var viewModel = new PagoTarjetaRegaloViewModel();

            if (!string.IsNullOrEmpty(payment_id))
            {
                var infoPago = await _paymentService.ObtenerDetallesPagoAsync(payment_id, HttpContext.RequestAborted);
                if (infoPago != null
                    && infoPago.Estado.Equals("approved", StringComparison.OrdinalIgnoreCase)
                    && infoPago.ExternalReference.StartsWith(PrefijoGiftCard, StringComparison.Ordinal)
                    && int.TryParse(infoPago.ExternalReference[PrefijoGiftCard.Length..], out var compraId))
                {
                    var compra = await _compraTarjetaRegaloQueryService.ObtenerPorIdAsync(compraId, HttpContext.RequestAborted);
                    if (compra != null && compra.UsuarioId == usuarioId)
                    {
                        // Idempotente: si el webhook ya la confirmó, devuelve true sin re-emitir.
                        viewModel.Confirmada = await _compraTarjetaRegaloService.ConfirmarPagoAsync(
                            compraId, infoPago.MontoPagado, infoPago.TransaccionId, HttpContext.RequestAborted);
                    }
                }
            }

            if (!viewModel.Confirmada)
            {
                viewModel.Mensaje = "Todavía no pudimos confirmar tu pago. Si ya lo hiciste, se va a acreditar automáticamente y vas a recibir las tarjetas por email.";
            }

            return View(viewModel);
        }

        [Authorize]
        [HttpGet("pago-fallido")]
        public IActionResult PagoFallido()
        {
            return View();
        }

        [Authorize]
        [HttpGet("mis-tarjetas")]
        public async Task<IActionResult> MisTarjetas()
        {
            var usuarioId = ObtenerUsuarioId();
            var email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

            var viewModel = new MisTarjetasRegaloViewModel
            {
                Tarjetas = await _tarjetaRegaloQueryService.ObtenerDelUsuarioAsync(usuarioId, email, HttpContext.RequestAborted),
                Compras = await _compraTarjetaRegaloQueryService.ObtenerDelUsuarioAsync(usuarioId, HttpContext.RequestAborted)
            };

            return View(viewModel);
        }

        private int ObtenerUsuarioId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (claim == null)
                throw new UnauthorizedAccessException();

            return int.Parse(claim.Value);
        }
    }
}
