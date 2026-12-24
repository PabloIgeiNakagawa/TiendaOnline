using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Security.Claims;
using TiendaOnline.Application.Envios;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Features.Shared;
using TiendaOnline.Features.Shared.Controllers;

namespace TiendaOnline.Features.Envios.Admin
{
    [Route("admin/envios")]
    [Authorize(Roles = "Administrador")]
    public class AdminEnviosController : AdminControllerBase
    {
        private const decimal CostoMaximoZona = 1_000_000m;
        private const decimal MontoMaximoEnvioGratis = 100_000_000m;

        private readonly IEnvioQueryService _envioQueryService;
        private readonly IEnvioCommandService _envioCommandService;
        private readonly ILogger<AdminEnviosController> _logger;

        public AdminEnviosController(IEnvioQueryService envioQueryService, IEnvioCommandService envioCommandService, ILogger<AdminEnviosController> logger)
        {
            _envioQueryService = envioQueryService;
            _envioCommandService = envioCommandService;
            _logger = logger;
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> Listado()
        {
            return View(await ArmarListadoAsync());
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(EditarZonaEnvioFormularioViewModel model)
        {
            // El listado siempre re-rende desde la DB: el POST solo trae esta fila.
            if (!TryParsearMonto(model.Costo, out var costo) || costo < 0m || costo > CostoMaximoZona)
            {
                TempData.SetMensajeError("Revisá el costo: tiene que ser un número entre 0 y 1.000.000.");
                ModelState.AddModelError("Costo", "El costo tiene que estar entre $0 y $1.000.000.");
                return View("Listado", await ArmarListadoAsync());
            }

            try
            {
                await _envioCommandService.GuardarZonaAsync(model.ZonaEnvioId, costo, model.Activa, HttpContext.RequestAborted);

                _logger.LogInformation("Zona de envío {ZonaEnvioId} guardada por {Admin}",
                    model.ZonaEnvioId, User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData.SetMensajeExito($"Costo de envío de {model.Provincia} actualizado.");
            }
            catch (DomainException ex)
            {
                // Guard de dominio (zona inexistente, costo negativo): mensaje curado del service.
                _logger.LogWarning(ex, "No se pudo guardar la zona de envío {ZonaEnvioId}: {Motivo}", model.ZonaEnvioId, ex.Message);
                TempData.SetMensajeError(ex.Message);
                return View("Listado", await ArmarListadoAsync());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al guardar la zona de envío {ZonaEnvioId}", model.ZonaEnvioId);
                TempData.SetMensajeError("No se pudo guardar la zona de envío. Intentá de nuevo en unos minutos.");
                return View("Listado", await ArmarListadoAsync());
            }

            return RedirectToAction(nameof(Listado));
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuardarEnvioGratis(EnvioGratisFormularioViewModel model)
        {
            if (!TryParsearMonto(model.EnvioGratisDesde, out var monto) || monto < 0m || monto > MontoMaximoEnvioGratis)
            {
                TempData.SetMensajeError("Revisá el monto para envío gratis: tiene que ser un número entre 0 y 100.000.000.");
                ModelState.AddModelError(nameof(model.EnvioGratisDesde), "El monto tiene que estar entre $0 y $100.000.000.");
                return View("Listado", await ArmarListadoAsync());
            }

            try
            {
                await _envioCommandService.GuardarEnvioGratisDesdeAsync(monto, HttpContext.RequestAborted);

                _logger.LogInformation("Umbral de envío gratis guardado por {Admin}: {Monto}",
                    User.FindFirstValue(ClaimTypes.NameIdentifier), monto);

                TempData.SetMensajeExito(monto > 0
                    ? $"Envío gratis activado para compras desde {monto:C0} de subtotal."
                    : "Envío gratis por monto desactivado.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo guardar el umbral de envío gratis: {Motivo}", ex.Message);
                TempData.SetMensajeError(ex.Message);
                return View("Listado", await ArmarListadoAsync());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al guardar el umbral de envío gratis");
                TempData.SetMensajeError("No se pudo guardar el umbral de envío gratis. Intentá de nuevo en unos minutos.");
                return View("Listado", await ArmarListadoAsync());
            }

            return RedirectToAction(nameof(Listado));
        }

        private async Task<EnvioListadoViewModel> ArmarListadoAsync()
        {
            var zonas = await _envioQueryService.ObtenerZonasAsync(HttpContext.RequestAborted);
            return new EnvioListadoViewModel
            {
                EnvioGratisDesde = await _envioQueryService.ObtenerEnvioGratisDesdeAsync(),
                Zonas = zonas.Select(z => new ZonaEnvioFormularioViewModel
                {
                    ZonaEnvioId = z.ZonaEnvioId,
                    Provincia = z.Provincia,
                    Costo = z.Costo,
                    Activa = z.Activa
                }).ToList()
            };
        }

        // El input type="number" del navegador envía punto decimal (formato invariant)
        // aunque la cultura global del server sea es-AR: el binder de decimal leería
        // "500.00" como 50000. Se acepta también coma decimal (es-AR) como fallback.
        private static bool TryParsearMonto(string? texto, out decimal monto)
        {
            var valor = texto?.Trim() ?? string.Empty;
            if (valor.Length == 0)
            {
                monto = 0m;
                return false;
            }

            var cultura = valor.Contains(',')
                ? CultureInfo.GetCultureInfo("es-AR")
                : CultureInfo.InvariantCulture;

            return decimal.TryParse(valor, NumberStyles.Number, cultura, out monto);
        }
    }
}
