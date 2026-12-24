using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Features.Shared;
using TiendaOnline.Features.Shared.Controllers;

namespace TiendaOnline.Features.TarjetasRegalo.Admin
{
    /// <summary>
    /// Panel de administración de tarjetas de regalo: listado y detalle de
    /// tarjetas, emisión manual/cortesía, anulación, catálogo de denominaciones
    /// y aprobación/rechazo de compras por transferencia.
    /// </summary>
    [Route("admin/tarjetas-regalo")]
    [Authorize(Roles = "Administrador")]
    public class AdminTarjetasRegaloController : AdminControllerBase
    {
        private readonly ITarjetaRegaloQueryService _tarjetaRegaloQueryService;
        private readonly ITarjetaRegaloCommandService _tarjetaRegaloCommandService;
        private readonly IMontoTarjetaRegaloService _montoTarjetaRegaloService;
        private readonly ICompraTarjetaRegaloQueryService _compraTarjetaRegaloQueryService;
        private readonly ICompraTarjetaRegaloService _compraTarjetaRegaloService;
        private readonly ILogger<AdminTarjetasRegaloController> _logger;

        public AdminTarjetasRegaloController(
            ITarjetaRegaloQueryService tarjetaRegaloQueryService,
            ITarjetaRegaloCommandService tarjetaRegaloCommandService,
            IMontoTarjetaRegaloService montoTarjetaRegaloService,
            ICompraTarjetaRegaloQueryService compraTarjetaRegaloQueryService,
            ICompraTarjetaRegaloService compraTarjetaRegaloService,
            ILogger<AdminTarjetasRegaloController> logger)
        {
            _tarjetaRegaloQueryService = tarjetaRegaloQueryService;
            _tarjetaRegaloCommandService = tarjetaRegaloCommandService;
            _montoTarjetaRegaloService = montoTarjetaRegaloService;
            _compraTarjetaRegaloQueryService = compraTarjetaRegaloQueryService;
            _compraTarjetaRegaloService = compraTarjetaRegaloService;
            _logger = logger;
        }

        [HttpGet("")]
        public async Task<IActionResult> Listado(EstadoTarjetaRegalo? estado, string? email, string? codigo)
        {
            var tarjetas = await _tarjetaRegaloQueryService.ObtenerParaAdminAsync(
                estado,
                string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                string.IsNullOrWhiteSpace(codigo) ? null : codigo.Trim(),
                HttpContext.RequestAborted);

            return View(new AdminTarjetasRegaloListadoViewModel
            {
                Tarjetas = tarjetas,
                Estado = estado,
                Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                Codigo = string.IsNullOrWhiteSpace(codigo) ? null : codigo.Trim()
            });
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Detalle(int id)
        {
            var tarjeta = await _tarjetaRegaloQueryService.ObtenerPorIdAsync(id, HttpContext.RequestAborted);
            if (tarjeta is null)
                return NotFound();

            var movimientos = await _tarjetaRegaloQueryService.ObtenerMovimientosAsync(id, HttpContext.RequestAborted);
            var compra = tarjeta.CompraTarjetaRegaloId is int compraId
                ? await _compraTarjetaRegaloQueryService.ObtenerPorIdAsync(compraId, HttpContext.RequestAborted)
                : null;

            return View(new AdminTarjetaRegaloDetalleViewModel
            {
                Tarjeta = tarjeta,
                Movimientos = movimientos,
                Compra = compra,
                PuedeAnular = tarjeta.Estado != EstadoTarjetaRegalo.Anulada
                    && (tarjeta.Saldo == 0 || tarjeta.Saldo == tarjeta.MontoInicial)
            });
        }

        [HttpGet("[action]")]
        public IActionResult Emitir()
        {
            return View(new AdminEmitirTarjetaRegaloViewModel());
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Emitir(AdminEmitirTarjetaRegaloViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            // Una fecha elegida en el calendario vale hasta el final de ese día.
            var vencimiento = model.FechaVencimiento.HasValue
                ? model.FechaVencimiento.Value.Date.AddDays(1).AddTicks(-1)
                : (DateTime?)null;

            try
            {
                var tarjeta = await _tarjetaRegaloCommandService.EmitirManualAsync(
                    new EmisionManualTarjetaRegaloDto(
                        model.Monto,
                        model.DestinatarioNombre.Trim(),
                        model.DestinatarioEmail.Trim(),
                        string.IsNullOrWhiteSpace(model.Mensaje) ? null : model.Mensaje.Trim(),
                        vencimiento),
                    HttpContext.RequestAborted);

                _logger.LogInformation(
                    "Tarjeta de regalo {TarjetaRegaloId} emitida manualmente por {Admin} (monto {Monto})",
                    tarjeta.TarjetaRegaloId, User.FindFirstValue(ClaimTypes.NameIdentifier), tarjeta.MontoInicial);

                TempData.SetMensajeExito($"Tarjeta {tarjeta.CodigoEnmascarado} emitida y enviada a {tarjeta.DestinatarioEmail}.");
                return RedirectToAction(nameof(Detalle), new { id = tarjeta.TarjetaRegaloId });
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo emitir la tarjeta de regalo manual: {Motivo}", ex.Message);
                ModelState.AddModelError(string.Empty, ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al emitir una tarjeta de regalo manual");
                ModelState.AddModelError(string.Empty, "No se pudo emitir la tarjeta. Intentá de nuevo en unos minutos.");
            }

            return View(model);
        }

        [HttpPost("[action]/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Anular(int id)
        {
            var tarjeta = await _tarjetaRegaloQueryService.ObtenerPorIdAsync(id, HttpContext.RequestAborted);
            if (tarjeta is null)
                return NotFound();

            if (tarjeta.Estado == EstadoTarjetaRegalo.Anulada)
            {
                TempData.SetMensajeExito("La tarjeta ya estaba anulada.");
                return RedirectToAction(nameof(Detalle), new { id });
            }

            try
            {
                await _tarjetaRegaloCommandService.AnularAsync(id, HttpContext.RequestAborted);

                _logger.LogInformation("Tarjeta de regalo {TarjetaRegaloId} anulada por {Admin}",
                    id, User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData.SetMensajeExito("La tarjeta se anuló.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo anular la tarjeta de regalo {TarjetaRegaloId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al anular la tarjeta de regalo {TarjetaRegaloId}", id);
                TempData.SetMensajeError("No se pudo anular la tarjeta. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Detalle), new { id });
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> Montos()
        {
            return View(new AdminMontosTarjetaRegaloViewModel
            {
                Montos = await _montoTarjetaRegaloService.ObtenerTodosAsync(HttpContext.RequestAborted)
            });
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearMonto(AdminMontoTarjetaRegaloFormViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData.SetMensajeError("Revisá el monto (mayor a cero) y el orden (entre 0 y 9999).");
                return RedirectToAction(nameof(Montos));
            }

            try
            {
                await _montoTarjetaRegaloService.CrearAsync(
                    new CrearMontoTarjetaRegaloDto(model.Monto, model.Orden), HttpContext.RequestAborted);

                _logger.LogInformation("Denominación de tarjeta de regalo {Monto} creada por {Admin}",
                    model.Monto, User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData.SetMensajeExito($"Se agregó la denominación de {model.Monto.ToString("C0")}.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo crear la denominación de tarjeta de regalo: {Motivo}", ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al crear una denominación de tarjeta de regalo");
                TempData.SetMensajeError("No se pudo guardar la denominación. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Montos));
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditarMonto(AdminMontoTarjetaRegaloFormViewModel model)
        {
            if (!ModelState.IsValid || model.MontoTarjetaRegaloId <= 0)
            {
                TempData.SetMensajeError("Revisá el monto (mayor a cero) y el orden (entre 0 y 9999).");
                return RedirectToAction(nameof(Montos));
            }

            try
            {
                await _montoTarjetaRegaloService.EditarAsync(
                    model.MontoTarjetaRegaloId,
                    new EditarMontoTarjetaRegaloDto(model.Monto, model.Activo, model.Orden),
                    HttpContext.RequestAborted);

                _logger.LogInformation("Denominación de tarjeta de regalo {MontoTarjetaRegaloId} actualizada por {Admin}",
                    model.MontoTarjetaRegaloId, User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData.SetMensajeExito("La denominación se actualizó.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo editar la denominación {MontoTarjetaRegaloId}: {Motivo}",
                    model.MontoTarjetaRegaloId, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al editar la denominación {MontoTarjetaRegaloId}", model.MontoTarjetaRegaloId);
                TempData.SetMensajeError("No se pudo guardar la denominación. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Montos));
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> Compras(EstadoCompraTarjetaRegalo? estado)
        {
            var compras = await _compraTarjetaRegaloQueryService.ObtenerParaAdminAsync(estado, HttpContext.RequestAborted);

            return View(new AdminComprasTarjetaRegaloViewModel
            {
                Compras = compras,
                Estado = estado
            });
        }

        [HttpPost("[action]/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AprobarCompra(int id)
        {
            try
            {
                var aprobada = await _compraTarjetaRegaloService.AprobarTransferenciaAsync(id, HttpContext.RequestAborted);
                if (aprobada)
                {
                    _logger.LogInformation("Compra de tarjetas de regalo {CompraId} aprobada por {Admin}",
                        id, User.FindFirstValue(ClaimTypes.NameIdentifier));
                    TempData.SetMensajeExito("Compra aprobada: las tarjetas se emitieron y se enviaron por email.");
                }
                else
                {
                    _logger.LogWarning("La compra de tarjetas de regalo {CompraId} no pudo aprobarse", id);
                    TempData.SetMensajeError("No se pudo aprobar la compra: el pago no coincide o la compra ya no está pendiente.");
                }
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo aprobar la compra de tarjetas de regalo {CompraId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al aprobar la compra de tarjetas de regalo {CompraId}", id);
                TempData.SetMensajeError("No se pudo aprobar la compra. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Compras));
        }

        [HttpPost("[action]/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RechazarCompra(int id, string? motivo)
        {
            try
            {
                await _compraTarjetaRegaloService.RechazarTransferenciaAsync(
                    id,
                    string.IsNullOrWhiteSpace(motivo) ? "Rechazada por el administrador." : motivo.Trim(),
                    HttpContext.RequestAborted);

                _logger.LogInformation("Compra de tarjetas de regalo {CompraId} rechazada por {Admin}",
                    id, User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData.SetMensajeExito("La compra se rechazó.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo rechazar la compra de tarjetas de regalo {CompraId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al rechazar la compra de tarjetas de regalo {CompraId}", id);
                TempData.SetMensajeError("No se pudo rechazar la compra. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Compras));
        }
    }
}
