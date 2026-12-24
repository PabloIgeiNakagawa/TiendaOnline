using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Security.Claims;
using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.Direcciones;
using TiendaOnline.Application.Envios;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Application.Usuarios.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Enums;
using TiendaOnline.Features.Shared;

namespace TiendaOnline.Features.Pedidos
{
    [Route("[controller]")]
    public class CheckoutController : Controller
    {
        private readonly ICarritoService _carritoService;
        private readonly IDireccionService _direccionService;
        private readonly ICreacionPedidoService _creacionPedidoService;
        private readonly IEstadosPedidoService _estadosPedidoService;
        private readonly IPaymentService _paymentService;
        private readonly IEnvioQueryService _envioQueryService;
        private readonly ITarjetaRegaloQueryService _tarjetaRegaloQueryService;
        private readonly ILogger<CheckoutController> _logger;

        public CheckoutController(
            ICarritoService carritoService,
            IDireccionService direccionService,
            ICreacionPedidoService creacionPedidoService,
            IEstadosPedidoService estadosPedidoService,
            IPaymentService paymentService,
            IEnvioQueryService envioQueryService,
            ITarjetaRegaloQueryService tarjetaRegaloQueryService,
            ILogger<CheckoutController> logger)
        {
            _carritoService = carritoService;
            _direccionService = direccionService;
            _creacionPedidoService = creacionPedidoService;
            _estadosPedidoService = estadosPedidoService;
            _paymentService = paymentService;
            _envioQueryService = envioQueryService;
            _tarjetaRegaloQueryService = tarjetaRegaloQueryService;
            _logger = logger;
        }

        // Cotización en vivo para el front: el POST nunca define el precio, esto es solo display.
        // El subtotal llega como query solo para el aviso de envío gratis; el server re-cotiza
        // con el subtotal real del carrito validado al finalizar la compra. Se parsea como
        // string con formato invariant: con la cultura global es-AR, el binder de decimal
        // leería "60000.5" como 600005 (el punto es separador de miles).
        [HttpGet("[action]")]
        public async Task<IActionResult> CotizarEnvio([FromQuery] string provincia, [FromQuery] string? subtotal = null)
        {
            var subtotalNumerico = decimal.TryParse(subtotal?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var monto)
                ? monto
                : 0m;
            var cotizacion = await _envioQueryService.CotizarEnvioAsync(provincia, subtotalNumerico, HttpContext.RequestAborted);
            return Ok(new
            {
                cotizacion.Costo,
                cotizacion.Permitida,
                cotizacion.EnvioGratis,
                cotizacion.EnvioGratisDesde
            });
        }

        // Validación en vivo del código de gift card: display para mostrar el
        // monto aplicable. El canje real se re-valida al crear el pedido.
        [Authorize]
        [HttpGet("[action]")]
        [EnableRateLimiting("tarjeta-regalo-validar")]
        public async Task<IActionResult> ValidarTarjetaRegalo([FromQuery] string? codigo, [FromQuery] decimal total)
        {
            var resultado = await _tarjetaRegaloQueryService.ValidarParaCheckoutAsync(
                codigo, total, HttpContext.RequestAborted);

            return Ok(new
            {
                valida = resultado.Valida,
                saldo = resultado.Saldo,
                montoAplicable = resultado.MontoAplicable,
                mensaje = resultado.Mensaje
            });
        }

        // Logueado: el checkout lee direcciones del perfil y crea pedidos con
        // UsuarioId. Sin esto, un anónimo con carrito en session llegaba a la
        // lectura del claim y explotaba en un 500: el [Authorize] lo manda al
        // login con ReturnUrl (el migrador le espera el carrito al volver).
        [Authorize]
        [HttpGet("[action]")]
        public async Task<IActionResult> CheckOut()
        {
            // Validamos ANTES de leer el carrito: ValidarStock refresca precio y stock
            // contra la BD; si algo cambió, avisamos y volvemos al carrito.
            var validacion = await _carritoService.ValidarStockAsync(HttpContext.RequestAborted);
            if (validacion.IsFailure)
            {
                TempData.SetMensajeError("No pudimos validar tu carrito. Probá de nuevo.");
                return RedirectToAction("Index", "Carritos");
            }

            if (!validacion.Value.TodoOK)
            {
                TempData.SetMensajeError(ArmarMensajeStockInsuficiente(validacion.Value.ItemsSinStock));
                return RedirectToAction("Index", "Carritos");
            }

            var items = validacion.Value.Items ?? await _carritoService.ObtenerAsync();

            if (items == null || items.Count == 0)
            {
                TempData.SetMensajeError("Tu carrito está vacío.");
                return RedirectToAction("Index", "Carritos");
            }

            var viewModel = new CheckOutViewModel
            {
                DireccionesGuardadas = MapearDireccionesGuardadas(
                    await _direccionService.ObtenerDireccionesAsync(ObtenerUsuarioId(), HttpContext.RequestAborted)),
                Items = MapearItems(items),
                SubTotal = items.Sum(i => i.Precio * i.Cantidad),
                CostoEnvio = 0, // display: el JS lo cotiza en vivo; el server re-cotiza al POST
                EnvioGratisDesde = await _envioQueryService.ObtenerEnvioGratisDesdeAsync(),
                MetodoPagoId = MetodoPago.MercadoPago // pre-seleccionado como en la vista
            };

            return View(viewModel);
        }

        // Wizard de una sola página: entrega + pago en un único POST (el paso de
        // Confirmación desapareció). El carrito vivo del service es la única fuente
        // de items: el POST no trae productos, ni precios, ni dinero.
        [Authorize]
        [HttpPost("[action]")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("checkout")]
        public async Task<IActionResult> FinalizarCompra(CheckOutViewModel model)
        {
            var usuarioId = ObtenerUsuarioId();

            // Última barrera antes de cobrar: stock y precio recién refrescados contra BD
            // (el POST no confía en lo que le llegó). Si algo no aguanta, al carrito.
            var validacion = await _carritoService.ValidarStockAsync(HttpContext.RequestAborted);
            if (validacion.IsFailure)
            {
                TempData.SetMensajeError("No pudimos validar tu carrito. Probá de nuevo.");
                return RedirectToAction("Index", "Carritos");
            }

            if (!validacion.Value.TodoOK)
            {
                TempData.SetMensajeError(ArmarMensajeStockInsuficiente(validacion.Value.ItemsSinStock));
                return RedirectToAction("Index", "Carritos");
            }

            // El carrito validado ya viene refrescado: es la única lectura del POST.
            var carritoItems = validacion.Value.Items ?? await _carritoService.ObtenerAsync();
            if (carritoItems == null || carritoItems.Count == 0)
            {
                TempData.SetMensajeError("Tu carrito está vacío.");
                return RedirectToAction("Index", "Carritos");
            }

            // Retiro en local no exige dirección; envío a domicilio exige una guardada
            // o una nueva con datos (los campos de la otra rama salen del ModelState).
            if (model.MetodoEntrega == MetodoEntrega.RetiroLocal)
            {
                QuitarErroresDeNuevaDireccion();
                ModelState.Remove(nameof(model.DireccionSeleccionadaId));
            }
            else if (model.MetodoEntrega == MetodoEntrega.EnvioDomicilio)
            {
                if (model.DireccionSeleccionadaId != null)
                {
                    QuitarErroresDeNuevaDireccion();
                }
                else if (string.IsNullOrEmpty(model.NuevaDireccion?.Calle))
                {
                    ModelState.AddModelError(string.Empty, "Debes seleccionar o ingresar una dirección.");
                }
            }

            // El default del enum (0) no es un método real: exigimos uno conocido.
            if (model.MetodoPagoId is not (MetodoPago.MercadoPago or MetodoPago.Transferencia))
            {
                ModelState.AddModelError(nameof(model.MetodoPagoId), "Seleccioná un método de pago.");
            }

            if (!ModelState.IsValid)
            {
                // Items y direcciones no viajan en el POST: se recargan para re-renderizar.
                return await VistaConDatosRecargadosAsync(model, carritoItems);
            }

            // Dirección de entrega: guardada → leída del usuario en la BD (ownership
            // server-side; el id del POST no es autorización); nueva → los datos del
            // form. El costo de envío NUNCA lo define el POST: se re-cotiza acá contra
            // la zona y el subtotal real (precios efectivos ya refrescados) y de este
            // valor sale el Total del pedido que se cobra. Envío gratis por umbral
            // también se decide acá: el front solo muestra el aviso.
            var subtotalProductos = carritoItems.Sum(i => i.Precio * i.Cantidad);
            DireccionDeEntrega? entrega = null;
            decimal costoEnvio = 0;
            if (model.MetodoEntrega == MetodoEntrega.EnvioDomicilio)
            {
                entrega = model.DireccionSeleccionadaId != null
                    ? await LeerDireccionGuardadaAsync(model.DireccionSeleccionadaId.Value, usuarioId)
                    : DireccionDeEntrega.DelFormulario(model.NuevaDireccion!);

                if (entrega == null)
                {
                    // Guardada borrada o ajena a este usuario: frenamos con mensaje
                    // claro — nunca pasamos con costo 0 fingiendo que la dirección vale.
                    TempData.SetMensajeError("La dirección seleccionada ya no está disponible. Elegí otra en el checkout.");
                    return RedirectToAction(nameof(CheckOut));
                }

                var cotizacion = await _envioQueryService.CotizarEnvioAsync(entrega.Provincia, subtotalProductos, HttpContext.RequestAborted);
                if (!cotizacion.Permitida)
                {
                    TempData.SetMensajeError($"No hacemos envíos a {entrega.Provincia}. Vuelve al checkout y elegí retiro en el local u otra dirección.");
                    return RedirectToAction(nameof(CheckOut));
                }
                costoEnvio = cotizacion.Costo;
            }

            var dto = new CrearPedidoDto
            {
                UsuarioId = usuarioId,
                MetodoPago = model.MetodoPagoId,
                EsEnvioADomicilio = model.MetodoEntrega == MetodoEntrega.EnvioDomicilio,
                EnvioCalle = entrega?.Calle,
                EnvioNumero = entrega?.Numero,
                EnvioPiso = entrega?.Piso,
                EnvioDepartamento = entrega?.Departamento,
                EnvioObservaciones = entrega?.Observaciones,
                EnvioLocalidad = entrega?.Localidad,
                EnvioProvincia = entrega?.Provincia,
                EnvioCodigoPostal = entrega?.CodigoPostal,
                CostoEnvio = costoEnvio,
                CodigoTarjetaRegalo = model.CodigoTarjetaRegalo,
                Items = carritoItems.Select(i => new CrearPedidoDetalleDto
                {
                    ProductoId = i.ProductoId,
                    Cantidad = i.Cantidad,
                    PrecioUnitario = i.Precio
                }).ToList()
            };

            try
            {
                // La dirección nueva se guarda ANTES de crear el pedido: si falla,
                // no queda un pedido huérfano que el usuario cree que no se hizo.
                // Solo la dirección cargada nueva se guarda en el perfil; la guardada ya vive ahí.
                if (entrega != null && entrega.EsNueva)
                {
                    await _direccionService.GuardarDireccionAsync(usuarioId, new DireccionDto
                    {
                        Etiqueta = entrega.Etiqueta,
                        Calle = entrega.Calle,
                        Numero = entrega.Numero,
                        Piso = entrega.Piso,
                        Departamento = entrega.Departamento,
                        Localidad = entrega.Localidad,
                        Provincia = entrega.Provincia,
                        CodigoPostal = entrega.CodigoPostal,
                        Observaciones = entrega.Observaciones
                    }, HttpContext.RequestAborted);
                }

                var pedido = await _creacionPedidoService.CrearPedidoYPrepararPagoAsync(dto, HttpContext.RequestAborted);

                // Cobertura total con gift card: el pedido nació pagado y en
                // preparación (sin pasarela). Se cierra el checkout como un pago
                // aprobado y se manda al detalle del pedido.
                var totalPedido = pedido.Items.Sum(i => i.Cantidad * i.PrecioUnitario) + pedido.CostoEnvio;
                if (pedido.MontoConTarjetaRegalo > 0 && pedido.MontoConTarjetaRegalo >= totalPedido)
                {
                    _creacionPedidoService.EncolarConfirmacionPedido(pedido);
                    await _carritoService.VaciarAsync();
                    TempData.SetMensajeExito("¡Pedido pagado con tu tarjeta de regalo! Te avisamos por email.");
                    return RedirectToAction("Detalles", "Pedidos", new { id = pedido.PedidoId });
                }

                if (model.MetodoPagoId == MetodoPago.MercadoPago)
                {
                    string urlPago;
                    try
                    {
                        urlPago = await _paymentService.GenerarPreferenciaPagoAsync(pedido, HttpContext.RequestAborted);
                    }
                    catch (Exception ex)
                    {
                        // El pedido ya existe: sin preferencia de pago quedaría activo
                        // y descontando stock sin que el cliente pueda pagarlo. Se
                        // cancela (compensación) y el carrito queda intacto.
                        await CompensarPedidoSinPreferenciaAsync(pedido.PedidoId, usuarioId, ex);
                        throw;
                    }

                    // Recién con la preferencia generada el pedido queda en pie: un
                    // pedido compensado no dispara la confirmación al cliente.
                    _creacionPedidoService.EncolarConfirmacionPedido(pedido);

                    return Redirect(urlPago);
                }

                // La transferencia no tiene un paso externo posterior que pueda
                // compensar el pedido: la confirmación sale con la creación.
                _creacionPedidoService.EncolarConfirmacionPedido(pedido);

                await _carritoService.VaciarAsync();
                TempData.SetMensajeExito("¡Pedido realizado con éxito!");
                return RedirectToAction("Instrucciones", "Pedidos", new { id = pedido.PedidoId });
            }
            catch (TarjetaRegaloNoDisponibleException ex)
            {
                // La gift card dejó de servir entre la validación y el POST (o se
                // agotó en otro pedido): volvemos al checkout para cambiar el código.
                _logger.LogWarning(ex, "Checkout rechazado por tarjeta de regalo no disponible (usuario {UsuarioId})", usuarioId);
                TempData.SetMensajeError(ex.Message);
                return RedirectToAction(nameof(CheckOut));
            }
            catch (DomainException ex)
            {
                // Guard de dominio (estado inválido, producto inexistente, etc.): mensaje curado del service.
                _logger.LogWarning(ex, "Checkout rechazado por reglas de negocio (usuario {UsuarioId}): {Motivo}", usuarioId, ex.Message);
                TempData.SetMensajeError(ex.Message);
                return RedirectToAction("Index", "Carritos");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo el checkout para el usuario {UsuarioId}", usuarioId);
                TempData.SetMensajeError("No pudimos generar el pedido. Revisá tu carrito e intentá de nuevo.");
                return RedirectToAction("Index", "Carritos");
            }
        }

        // Compensación best-effort: si la preferencia de MP no se pudo generar, el
        // pedido recién creado se cancela. El token del request puede venir abortado
        // (fue justamente el fallo): la limpieza usa CancellationToken.None.
        private async Task CompensarPedidoSinPreferenciaAsync(int pedidoId, int usuarioId, Exception causa)
        {
            try
            {
                await _estadosPedidoService.PedidoCanceladoAsync(pedidoId, CancellationToken.None);
                _logger.LogWarning(causa,
                    "No se pudo generar la preferencia de pago del pedido {PedidoId}; se canceló el pedido y el carrito queda intacto (usuario {UsuarioId})",
                    pedidoId, usuarioId);
            }
            catch (Exception exCompensacion)
            {
                _logger.LogError(exCompensacion,
                    "Falló la cancelación compensatoria del pedido {PedidoId} (usuario {UsuarioId}): el pedido pudo quedar activo sin preferencia de pago",
                    pedidoId, usuarioId);
            }
        }

        // Datos de la entrega a domicilio: de una dirección guardada (leída del
        // usuario logueado — ajena/borrada → null y el caller informa) o de la
        // nueva que el usuario completó en el form. EsNueva decide si al cerrar el
        // pedido la dirección se guarda en el perfil.
        private sealed record DireccionDeEntrega(
            bool EsNueva,
            string Etiqueta,
            string Calle,
            string Numero,
            string? Piso,
            string? Departamento,
            string Localidad,
            string Provincia,
            string CodigoPostal,
            string? Observaciones)
        {
            public static DireccionDeEntrega DelFormulario(CheckOutDatosViewModel d) => new(
                EsNueva: true,
                Etiqueta: d.Etiqueta,
                Calle: d.Calle,
                Numero: d.Numero,
                Piso: d.Piso,
                Departamento: d.Departamento,
                Localidad: d.Localidad,
                Provincia: d.Provincia,
                CodigoPostal: d.CodigoPostal,
                Observaciones: d.Observaciones ?? string.Empty);
        }

        // Dirección guardada del usuario logueado: ajena/borrada → null (el caller
        // informa con mensaje amable). El id que decide es el del POST pero la
        // lectura solo alcanza sus direcciones.
        private async Task<DireccionDeEntrega?> LeerDireccionGuardadaAsync(int direccionId, int usuarioId)
        {
            var dir = await _direccionService.ObtenerDelUsuarioAsync(direccionId, usuarioId, HttpContext.RequestAborted);
            return dir == null ? null : new DireccionDeEntrega(
                EsNueva: false,
                Etiqueta: dir.Etiqueta,
                Calle: dir.Calle,
                Numero: dir.Numero,
                Piso: dir.Piso,
                Departamento: dir.Departamento,
                Localidad: dir.Localidad,
                Provincia: dir.Provincia,
                CodigoPostal: dir.CodigoPostal,
                Observaciones: dir.Observaciones ?? string.Empty);
        }

        private void QuitarErroresDeNuevaDireccion()
        {
            foreach (var key in ModelState.Keys.Where(k => k.StartsWith("NuevaDireccion")).ToList())
            {
                ModelState.Remove(key);
            }
        }

        // Re-render del wizard con errores de ModelState: el carrito ya validado y
        // las direcciones del perfil se reinyectan (el POST no los trae).
        private async Task<IActionResult> VistaConDatosRecargadosAsync(CheckOutViewModel model, List<ItemCarrito> carritoItems)
        {
            model.Items = MapearItems(carritoItems);
            model.SubTotal = carritoItems.Sum(i => i.Precio * i.Cantidad);
            model.CostoEnvio = 0; // display: sin re-cotización en el re-render
            model.EnvioGratisDesde = await _envioQueryService.ObtenerEnvioGratisDesdeAsync();

            model.DireccionesGuardadas = MapearDireccionesGuardadas(
                await _direccionService.ObtenerDireccionesAsync(ObtenerUsuarioId(), HttpContext.RequestAborted));

            return View("CheckOut", model);
        }

        private static List<CheckOutItemViewModel> MapearItems(List<ItemCarrito> items)
            => items.Select(i => new CheckOutItemViewModel
            {
                ProductoId = i.ProductoId,
                Nombre = i.Nombre,
                Precio = i.Precio,
                PrecioLista = i.PrecioLista,
                Cantidad = i.Cantidad,
                ImagenUrl = i.ImagenUrl
            }).ToList();

        private static List<DireccionGuardadaViewModel> MapearDireccionesGuardadas(List<DireccionDto> direcciones)
            => direcciones.Select(d => new DireccionGuardadaViewModel
            {
                DireccionId = d.DireccionId,
                Etiqueta = d.Etiqueta,
                Calle = d.Calle,
                Numero = d.Numero,
                Piso = d.Piso,
                Departamento = d.Departamento,
                Localidad = d.Localidad,
                Provincia = d.Provincia,
                CodigoPostal = d.CodigoPostal
            }).ToList();

        // Mensaje único para TempData: lista los productos con stock insuficiente y cuánto quedó.
        private static string ArmarMensajeStockInsuficiente(List<StockInsuficienteDto> itemsSinStock)
            => "Hay productos con stock insuficiente: "
               + string.Join(
                   ", ",
                   itemsSinStock.Select(i => i.StockDisponible == 0
                       ? $"{i.Nombre} (sin stock)"
                       : $"{i.Nombre} (quedan {i.StockDisponible})"))
               + ". Revisá tu carrito para ajustar cantidades.";

        private int ObtenerUsuarioId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);

            if (claim == null) throw new UnauthorizedAccessException();

            return int.Parse(claim.Value);
        }
    }
}
