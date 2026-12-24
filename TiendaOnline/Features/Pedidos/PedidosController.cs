using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Application.Pedidos.Queries;
using TiendaOnline.Application.Usuarios.Queries;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.Pedidos
{
    [Route("[controller]")]
    public class PedidosController : Controller
    {
        private readonly IPedidoQueryService _pedidoQueryService;
        private readonly IConfirmacionPagoService _confirmacionPagoService;
        private readonly IGestionTransferenciaService _gestionTransferenciaService;
        private readonly IEstadosPedidoService _estadosPedidoService;
        private readonly ICarritoService _carritoService;
        private readonly IPaymentService _paymentService;
        private readonly IComprobantePdfService _comprobantePdfService;
        private readonly IAppSettingsService _appSettingsService;
        private readonly IUsuarioQueryService _usuarioQueryService;
        private readonly ILogger<PedidosController> _logger;

        public PedidosController(IPedidoQueryService pedidoQueryService, IConfirmacionPagoService confirmacionPagoService, IGestionTransferenciaService gestionTransferenciaService, IEstadosPedidoService estadosPedidoService, ICarritoService carritoService, IPaymentService paymentService, IComprobantePdfService comprobantePdfService, IAppSettingsService appSettingsService, IUsuarioQueryService usuarioQueryService, ILogger<PedidosController> logger)
        {
            _pedidoQueryService = pedidoQueryService;
            _confirmacionPagoService = confirmacionPagoService;
            _gestionTransferenciaService = gestionTransferenciaService;
            _estadosPedidoService = estadosPedidoService;
            _carritoService = carritoService;
            _paymentService = paymentService;
            _comprobantePdfService = comprobantePdfService;
            _appSettingsService = appSettingsService;
            _usuarioQueryService = usuarioQueryService;
            _logger = logger;
        }

        [Authorize]
        [HttpGet("[action]")]
        public async Task<IActionResult> MisPedidos(string? estado = null)
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (claim == null)
            {
                return Unauthorized();
            }

            int usuarioId = int.Parse(claim.Value);

            var pedidos = await _pedidoQueryService.ObtenerPedidosDeUsuarioAsync(usuarioId, HttpContext.RequestAborted);

            var items = pedidos
                .OrderByDescending(p => p.FechaPedido)
                .Select(p => new PedidoListaViewModel
                {
                    PedidoId = p.PedidoId,
                    FechaPedido = p.FechaPedido,
                    FechaEnvio = p.FechaEnvio,
                    FechaEntrega = p.FechaEntrega,
                    FechaCancelado = p.FechaCancelado,
                    Total = p.Total,
                    CantidadItems = p.CantidadItems,
                    Productos = p.Productos.Select(x => new PedidoProductoListaViewModel
                    {
                        Nombre = x.Nombre,
                        ImagenUrl = x.ImagenUrl,
                        Cantidad = x.Cantidad
                    }).ToList(),
                    Estado = (EstadoPedido)p.EstadoId,
                    EstadoPago = (EstadoPago)p.EstadoPagoId,
                    MetodoPagoId = (MetodoPago)p.MetodoPagoId,
                    ComprobanteUrl = p.ComprobanteUrl
                })
                .ToList();

            // El filtro por estado es client-side (MisPedidos.js): TODAS las
            // tarjetas viajan al DOM con su data-estado-grupo. El ?estado= de la
            // URL solo pre-marca el chip activo y pre-oculta las tarjetas que no
            // coinciden — así un refresh o link compartido no muestra un flash
            // de la lista completa.
            var viewmodel = new MisPedidosViewModel
            {
                EstadoFiltro = estado,
                ConteoTodos = items.Count,
                ConteoEnCurso = items.Count(p => !p.EstaEntregado && !p.EstaCancelado),
                ConteoEntregados = items.Count(p => p.EstaEntregado),
                ConteoCancelados = items.Count(p => p.EstaCancelado),
                Pedidos = items
            };

            return View(viewmodel);
        }

        [Authorize(Policy = "VeDetallesDelPedido")]
        [HttpGet("Detalles/{id}")]
        public async Task<IActionResult> Detalles(int id)
        {
            var pedido = await _pedidoQueryService.ObtenerPedidoConDetallesAsync(id, HttpContext.RequestAborted);
            if (pedido == null)
                return NotFound();

            var subtotal = pedido.Items.Sum(d => d.Cantidad * d.PrecioUnitario);

            var viewModel = new PedidoDetalleViewModel
            {
                PedidoId = pedido.PedidoId,
                FechaPedido = pedido.FechaPedido,
                FechaEnPreparacion = pedido.FechaEnPreparacion,
                FechaEnvio = pedido.FechaEnvio,
                FechaEntrega = pedido.FechaEntrega,
                FechaCancelado = pedido.FechaCancelado,
                Estado = (EstadoPedido)pedido.EstadoId,
                EstadoPago = (EstadoPago)pedido.EstadoPagoId,
                MetodoPagoId = (MetodoPago)pedido.MetodoPagoId,

                UsuarioNombre = pedido.UsuarioNombre,
                UsuarioEmail = pedido.UsuarioEmail,
                UsuarioTelefono = pedido.UsuarioTelefono,

                DireccionCompleta = pedido.DireccionCompleta,
                Observaciones = pedido.Observaciones,

                RepartidorId = pedido.RepartidorId,
                RepartidorNombre = pedido.RepartidorNombre,
                RepartidoresDisponibles = User.IsInRole("Administrador")
                    && ((EstadoPedido)pedido.EstadoId is EstadoPedido.EnPreparacion or EstadoPedido.Enviado)
                    ? await _usuarioQueryService.ObtenerRepartidoresActivosAsync(HttpContext.RequestAborted)
                    : new(),

                Items = pedido.Items.Select(d => new PedidoItemViewModel
                {
                    ProductoNombre = d.ProductoNombre,
                    ProductoImagenUrl = d.ProductoImagenUrl,
                    Cantidad = d.Cantidad,
                    PrecioUnitario = d.PrecioUnitario
                }).ToList(),

                Subtotal = subtotal,
                Total = subtotal + pedido.CostoEnvio,
                CostoEnvio = pedido.CostoEnvio,

                TransaccionPagoId = pedido.TransaccionPagoId,
                ComprobanteUrl = pedido.ComprobanteUrl,
                FechaComprobante = pedido.FechaComprobante,

                EsAdmin = User.IsInRole("Administrador"),
                EsRepartidor = User.IsInRole("Repartidor"),
                EsPropioPedido = pedido.UsuarioId.ToString() ==
                                 User.FindFirstValue(ClaimTypes.NameIdentifier),
                EsMiEntrega = pedido.RepartidorId?.ToString() ==
                              User.FindFirstValue(ClaimTypes.NameIdentifier),
            };

            return View(viewModel);
        }

        /// <summary>
        /// Posición del repartidor para el mapa del detalle. Solo existe mientras
        /// el pedido está Enviado y el repartidor comparte ubicación; la policy es
        /// la misma que la del detalle (dueño, admin o repartidor en curso).
        /// </summary>
        [Authorize(Policy = "VeDetallesDelPedido")]
        [HttpGet("Ubicacion/{id:int}")]
        public async Task<IActionResult> Ubicacion(int id)
        {
            var ubicacion = await _pedidoQueryService.ObtenerUbicacionRepartidorAsync(id, HttpContext.RequestAborted);

            if (ubicacion == null) return Ok(new { disponible = false });

            return Ok(new
            {
                disponible = true,
                ubicacion.RepartidorNombre,
                ubicacion.Latitud,
                ubicacion.Longitud,
                ubicacion.PrecisionMetros,
                ubicacion.SegundosDesdeActualizacion
            });
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpGet("[action]")]
        public async Task<IActionResult> Instrucciones(int id)
        {
            var datos = await _pedidoQueryService.ObtenerInstruccionesTransferenciaAsync(id, HttpContext.RequestAborted);
            if (datos == null) return NotFound();

            var viewModel = new InstruccionesTransferenciaViewModel
            {
                PedidoId = datos.PedidoId,
                Total = datos.Total,
                MontoConTarjetaRegalo = datos.MontoConTarjetaRegalo,
                ComprobanteUrl = datos.ComprobanteUrl,
                PuedeSubirComprobante = datos.PuedeSubirComprobante,
                Vencido = datos.Vencido,
                Cbu = _appSettingsService.GetValue(AppSettingsKeys.TransferenciaCbu) ?? string.Empty,
                Alias = _appSettingsService.GetValue(AppSettingsKeys.TransferenciaAlias) ?? string.Empty,
                Titular = _appSettingsService.GetValue(AppSettingsKeys.TransferenciaTitular) ?? string.Empty
            };

            return View(viewModel);
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("subir-comprobante")]
        public async Task<IActionResult> SubirComprobante(int id, IFormFile archivo)
        {
            const int TamanoMaximoComprobante = 5 * 1024 * 1024; // 5 MB
            string[] extensionesValidas = [".jpg", ".jpeg", ".png", ".pdf"];

            if (archivo == null || archivo.Length == 0)
            {
                TempData.SetMensajeError("Adjuntá el comprobante para poder verificarlo.");
                return RedirectToAction("Instrucciones", new { id });
            }

            var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
            if (!extensionesValidas.Contains(extension))
            {
                TempData.SetMensajeError("Formato no admitido. Usá JPG, PNG o PDF.");
                return RedirectToAction("Instrucciones", new { id });
            }

            if (archivo.Length > TamanoMaximoComprobante)
            {
                TempData.SetMensajeError("El archivo supera el máximo de 5 MB.");
                return RedirectToAction("Instrucciones", new { id });
            }

            try
            {
                await using var stream = archivo.OpenReadStream();
                await _gestionTransferenciaService.GuardarComprobanteAsync(id, stream, $"Pedido-{id:D6}{extension}", HttpContext.RequestAborted);
                _logger.LogInformation("Comprobante subido para el pedido {PedidoId}", id);
                TempData.SetMensajeExito("Comprobante recibido. Te avisamos cuando verifiquemos el pago.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo registrar el comprobante del pedido {PedidoId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
                return RedirectToAction("Instrucciones", new { id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo la subida del comprobante del pedido {PedidoId}", id);
                TempData.SetMensajeError("No pudimos subir el comprobante. Intentá de nuevo en unos minutos.");
                return RedirectToAction("Instrucciones", new { id });
            }

            return RedirectToAction("Detalles", new { id });
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpPost("Cancelar/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(int id)
        {
            var pedido = await _pedidoQueryService.ObtenerEstadoPedidoAsync(id, HttpContext.RequestAborted);
            if (pedido == null)
                return NotFound();

            // Solo el pedido que todavía no entró en preparación se cancela desde
            // la cuenta: una vez EnPreparacion el pago ya está aprobado y el dinero
            // cobrado — ese caso es de devoluciones, no de cancelación self-service.
            if (pedido.EstadoId != (int)EstadoPedido.Nuevo)
            {
                TempData.SetMensajeError("Este pedido ya está en proceso. Para cancelarlo o pedir una devolución, contactanos.");
                return RedirectToAction("Detalles", new { id });
            }

            // Carrera entre el cliente y el admin: si el pago quedó aprobado en el
            // medio (pedido todavía Nuevo por un instante), no cancelamos desde acá.
            if (pedido.EstadoPagoId == (int)EstadoPago.Aprobado)
            {
                TempData.SetMensajeError("Este pedido ya está pago. Escribinos y coordinamos la devolución.");
                return RedirectToAction("Detalles", new { id });
            }

            try
            {
                // Misma maquinaria que el panel: claim interno por estado + devolución
                // de stock cuando corresponde. Si otro request la ganó, los guards del
                // service devuelven el motivo curado.
                var quedoReembolsado = await _estadosPedidoService.PedidoCanceladoAsync(id, HttpContext.RequestAborted);
                _logger.LogInformation("Pedido {PedidoId} cancelado por su dueño", id);
                TempData.SetMensajeExito(quedoReembolsado
                    ? "Tu pedido fue cancelado y el pago quedó Reembolsado. Te contactamos para coordinar la devolución."
                    : "Tu pedido fue cancelado.");
            }
            catch (DomainException ex)
            {
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo la cancelación del pedido {PedidoId} por su dueño", id);
                TempData.SetMensajeError("No pudimos cancelar el pedido. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction("Detalles", new { id });
        }

        // Mensaje del front según el motivo con el que el pago no pudo confirmarse.
        private static string MotivoPagoALegible(MotivoPago motivo) => motivo switch
        {
            MotivoPago.MontoNoCoincide => "Recibimos el pago con un monto distinto al del pedido. Contactanos para revisarlo.",
            MotivoPago.StockInsuficiente => "El pago llegó, pero ya no hay stock del pedido. Contactanos para coordinar la solución.",
            MotivoPago.PedidoNoEncontrado => "No encontramos el pedido asociado al pago. Contactanos para revisarlo.",
            MotivoPago.PedidoVencido => "El pago llegó fuera del plazo del pedido. Contactanos para revisarlo.",
            _ => "El pago llegó cuando el pedido ya estaba procesado. Si no coincide con lo que ves, contactanos."
        };

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpGet("[action]")]
        public async Task<IActionResult> PagoExitoso([FromQuery] string external_reference, [FromQuery] string payment_id)
        {
            // La vista de éxito se renderiza SOLO con la confirmación aplicada: el
            // query string es input del navegador y un pago no aprobado, ajeno o
            // todavía no visible en MP no puede terminar en "¡Gracias por tu compra!".
            var pagoConfirmado = false;

            if (!string.IsNullOrEmpty(payment_id))
            {
                var infoPago = await _paymentService.ObtenerDetallesPagoAsync(payment_id, HttpContext.RequestAborted);
                if (infoPago != null && infoPago.Estado == "approved")
                {
                    // El pago tiene que ser del pedido que el retorno declara: si el
                    // external_reference no coincide con el del pago, no se confirma
                    // nada (evita confirmar el pedido de otro con un payment_id ajeno).
                    if (!int.TryParse(external_reference, out var pedidoDeLaReferencia)
                        || pedidoDeLaReferencia != infoPago.PedidoId)
                    {
                        _logger.LogWarning(
                            "Pago {PaymentId} del pedido {PedidoId} no coincide con external_reference {ExternalReference}; no se confirma.",
                            payment_id, infoPago.PedidoId, external_reference);
                        TempData.SetMensajeError("No pudimos verificar que el pago corresponda a este pedido. Si te cobraron, contactanos.");
                    }
                    else
                    {
                        var resultadoPago = await _confirmacionPagoService.ConfirmarPagoAsync(infoPago, HttpContext.RequestAborted);
                        // Confirmado y YaConfirmado son las dos únicas salidas en las que el pago está aprobado acá.
                        if (resultadoPago.Confirmado)
                        {
                            pagoConfirmado = true;
                            await _carritoService.VaciarAsync();
                            TempData.SetMensajeExito(resultadoPago.Motivo == MotivoPago.YaConfirmado
                                ? "Tu pago ya estaba confirmado."
                                : "¡Pago confirmado exitosamente!");
                        }
                        else
                        {
                            TempData.SetMensajeError(MotivoPagoALegible(resultadoPago.Motivo));
                        }
                    }
                }
                else
                {
                    // Sin detalle de MP o con un estado no aprobado todavía no hay
                    // éxito que mostrar: el webhook es la fuente de verdad y el pedido
                    // se actualiza solo cuando el pago se acredite.
                    TempData.SetMensajeError("Todavía no pudimos confirmar tu pago. Si ya lo hiciste, se va a acreditar automáticamente.");
                }
            }

            ViewBag.PedidoId = external_reference;
            ViewBag.PagoId = payment_id;
            ViewBag.PagoConfirmado = pagoConfirmado;

            return View();
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpGet("[action]")]
        public IActionResult PagoFallido([FromQuery] string external_reference)
        {
            ViewBag.PedidoId = external_reference;
            return View();
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [HttpPost("[action]/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReintentarPago(int id)
        {
            // El id va por route: es el único valor que el policy handler resuelve
            // (vivo en el body del form, el endpoint respondía 403 siempre).
            var pedidoDto = await _confirmacionPagoService.ObtenerDatosParaPagoAsync(id, HttpContext.RequestAborted);

            if (pedidoDto == null) return NotFound();

            var urlPago = await _paymentService.GenerarPreferenciaPagoAsync(pedidoDto, HttpContext.RequestAborted);

            return Redirect(urlPago);
        }

        [Authorize(Policy = "EsDuenioDelPedido")]
        [EnableRateLimiting("comprobante")]
        [HttpGet("[action]")]
        public async Task<IActionResult> ComprobantePDF(int id)
        {
            var comprobanteDto = await _pedidoQueryService.ObtenerComprobanteDtoAsync(id, HttpContext.RequestAborted);
            if (comprobanteDto == null)
            {
                return NotFound();
            }

            // Solo generar PDF si el pago está aprobado
            if (comprobanteDto.EstadoPagoId != (int)EstadoPago.Aprobado)
            {
                TempData.SetMensajeError("El comprobante solo está disponible para pagos aprobados.");
                return RedirectToAction("Detalles", new { id });
            }

            try
            {
                var pdfBytes = await _comprobantePdfService.GenerarComprobanteAsync(comprobanteDto);

                return File(pdfBytes, "application/pdf", $"Comprobante_Pedido_{id:D6}.pdf");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generando comprobante PDF para pedido {PedidoId}", id);
                TempData.SetMensajeError("No se pudo generar el comprobante. Intente nuevamente más tarde.");
                return RedirectToAction("Detalles", new { id });
            }
        }
    }
}
