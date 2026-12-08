using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using TiendaOnline.Application.Caracteristicas.Commands;
using TiendaOnline.Application.Caracteristicas.Common;
using TiendaOnline.Application.Caracteristicas.Queries;
using TiendaOnline.Application.Categorias.Queries;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Features.Shared;
using TiendaOnline.Features.Shared.Controllers;

namespace TiendaOnline.Features.Caracteristicas
{
    [Route("admin/caracteristicas")]
    [Authorize(Roles = "Administrador")]
    public class CaracteristicasController : AdminControllerBase
    {
        private readonly ICaracteristicaQueryService _caracteristicaQueryService;
        private readonly ICaracteristicaCommandService _caracteristicaCommandService;
        private readonly ICategoriaQueryService _categoriaQueryService;
        private readonly ILogger<CaracteristicasController> _logger;

        public CaracteristicasController(
            ICaracteristicaQueryService caracteristicaQueryService,
            ICaracteristicaCommandService caracteristicaCommandService,
            ICategoriaQueryService categoriaQueryService,
            ILogger<CaracteristicasController> logger)
        {
            _caracteristicaQueryService = caracteristicaQueryService;
            _caracteristicaCommandService = caracteristicaCommandService;
            _categoriaQueryService = categoriaQueryService;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Index(int? categoriaId)
        {
            // Solo las categorías donde se pueden cargar productos (con padre y
            // sin hijos, la misma regla del alta y la edición): definir campos en
            // una categoría padre no tendría efecto, porque el formulario de
            // producto nunca la ofrece.
            var categorias = (await _categoriaQueryService.ObtenerCategoriasHojaAsync(HttpContext.RequestAborted))
                .Where(c => c.CategoriaPadreId != null)
                .ToList();

            // Sin selección (o con un id que ya no existe) se muestra la primera
            // categoría: el selector siempre tiene una opción consistente.
            var seleccionada = categorias.FirstOrDefault(c => c.CategoriaId == categoriaId)?.CategoriaId
                ?? categorias.FirstOrDefault()?.CategoriaId;

            var caracteristicas = seleccionada is int id
                ? (await _caracteristicaQueryService.ObtenerPorCategoriaAsync(id, HttpContext.RequestAborted)).ToList()
                : new List<CaracteristicaCategoriaDto>();

            return View(new CaracteristicaListadoViewModel
            {
                CategoriaId = seleccionada,
                CategoriaNombre = categorias.FirstOrDefault(c => c.CategoriaId == seleccionada)?.Nombre,
                Categorias = categorias,
                Caracteristicas = caracteristicas
            });
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> PorCategoria(int categoriaId, int? productoId)
        {
            // Insumo del formulario de producto: campos de la categoría con el
            // valor actual del producto (vacío en el alta).
            var campos = await _caracteristicaQueryService
                .ObtenerConValoresDeProductoAsync(categoriaId, productoId, HttpContext.RequestAborted);

            return Json(campos);
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Crear(CaracteristicaFormularioViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData.SetMensajeError("Revisá el nombre y el orden de la característica.");
                return RedirectToAction(nameof(Index), new { categoriaId = model.CategoriaId });
            }

            try
            {
                await _caracteristicaCommandService.CrearAsync(model.CategoriaId, model.Nombre, model.Orden, HttpContext.RequestAborted);
                _logger.LogInformation("Característica \"{Nombre}\" creada en categoría {CategoriaId} por {Admin}",
                    model.Nombre, model.CategoriaId, User.FindFirstValue(ClaimTypes.NameIdentifier));
                TempData.SetMensajeExito($"La característica \"{model.Nombre.Trim()}\" se agregó.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo crear la característica \"{Nombre}\" en categoría {CategoriaId}: {Motivo}",
                    model.Nombre, model.CategoriaId, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al crear la característica \"{Nombre}\" en categoría {CategoriaId}",
                    model.Nombre, model.CategoriaId);
                TempData.SetMensajeError("No se pudo guardar la característica. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Index), new { categoriaId = model.CategoriaId });
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(CaracteristicaFormularioViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData.SetMensajeError("Revisá el nombre y el orden de la característica.");
                return RedirectToAction(nameof(Index), new { categoriaId = model.CategoriaId });
            }

            try
            {
                await _caracteristicaCommandService.EditarAsync(model.CaracteristicaCategoriaId, model.Nombre, model.Orden, HttpContext.RequestAborted);
                _logger.LogInformation("Característica {CaracteristicaCategoriaId} editada por {Admin}",
                    model.CaracteristicaCategoriaId, User.FindFirstValue(ClaimTypes.NameIdentifier));
                TempData.SetMensajeExito("La característica se actualizó.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo editar la característica {CaracteristicaCategoriaId}: {Motivo}",
                    model.CaracteristicaCategoriaId, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al editar la característica {CaracteristicaCategoriaId}", model.CaracteristicaCategoriaId);
                TempData.SetMensajeError("No se pudo guardar la característica. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Index), new { categoriaId = model.CategoriaId });
        }

        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Eliminar(int id, int categoriaId)
        {
            try
            {
                await _caracteristicaCommandService.EliminarAsync(id, HttpContext.RequestAborted);
                _logger.LogInformation("Característica {CaracteristicaCategoriaId} eliminada por {Admin}",
                    id, User.FindFirstValue(ClaimTypes.NameIdentifier));
                TempData.SetMensajeExito("La característica y sus valores se eliminaron.");
            }
            catch (DomainException ex)
            {
                _logger.LogWarning(ex, "No se pudo eliminar la característica {CaracteristicaCategoriaId}: {Motivo}", id, ex.Message);
                TempData.SetMensajeError(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo al eliminar la característica {CaracteristicaCategoriaId}", id);
                TempData.SetMensajeError("No se pudo eliminar la característica. Intentá de nuevo en unos minutos.");
            }

            return RedirectToAction(nameof(Index), new { categoriaId });
        }
    }
}
