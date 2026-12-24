using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.MovimientosStock.Commands;
using TiendaOnline.Application.Ofertas;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Outbox;

namespace TiendaOnline.Infrastructure.Services.Pedidos
{
    public class CreacionPedidoService : ICreacionPedidoService
    {
        private readonly TiendaContext _context;
        private readonly IOfertaQueryService _ofertaQueryService;
        private readonly IMovimientoStockCommandService _movimientoStockCommandService;
        private readonly ITarjetaRegaloCommandService _tarjetaRegaloCommandService;
        private readonly ILogger<CreacionPedidoService> _logger;

        public CreacionPedidoService(
            TiendaContext context,
            IOfertaQueryService ofertaQueryService,
            IMovimientoStockCommandService movimientoStockCommandService,
            ITarjetaRegaloCommandService tarjetaRegaloCommandService,
            ILogger<CreacionPedidoService> logger)
        {
            _context = context;
            _ofertaQueryService = ofertaQueryService;
            _movimientoStockCommandService = movimientoStockCommandService;
            _tarjetaRegaloCommandService = tarjetaRegaloCommandService;
            _logger = logger;
        }

        public async Task<PedidoPagoDto> CrearPedidoYPrepararPagoAsync(CrearPedidoDto dto, CancellationToken ct = default)
        {
            if (dto.Items == null || !dto.Items.Any())
                throw new PedidoNoValidoException("El pedido no tiene ítems.");

            using var transaction = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                // CONSOLIDAMOS items por ProductoId para evitar duplicados
                var itemsAgrupados = dto.Items
                    .GroupBy(i => i.ProductoId)
                    .Select(g => new CrearPedidoDetalleDto
                    {
                        ProductoId = g.Key,
                        Cantidad = g.Sum(x => x.Cantidad),
                        PrecioUnitario = g.First().PrecioUnitario
                    })
                    .ToList();

                var pedido = new Pedido
                {
                    UsuarioId = dto.UsuarioId,
                    MetodoPago = dto.MetodoPago,
                    EsEnvioADomicilio = dto.EsEnvioADomicilio,
                    EnvioCalle = dto.EnvioCalle,
                    EnvioNumero = dto.EnvioNumero,
                    EnvioPiso = dto.EnvioPiso,
                    EnvioDepartamento = dto.EnvioDepartamento,
                    EnvioObservaciones = dto.EnvioObservaciones,
                    EnvioLocalidad = dto.EnvioLocalidad,
                    EnvioProvincia = dto.EnvioProvincia,
                    EnvioCodigoPostal = dto.EnvioCodigoPostal,
                    CostoEnvio = dto.CostoEnvio,
                    FechaPedido = DateTime.Now,
                    Estado = EstadoPedido.Nuevo,
                    EstadoPago = EstadoPago.Pendiente,
                    DetallesPedido = new List<DetallePedido>()
                };

                // Dos lecturas para todo el pedido (productos y ofertas vigentes):
                // el snapshot no depende de una query por ítem.
                var productoIds = itemsAgrupados.Select(i => i.ProductoId).ToList();
                var productosPorId = await _context.Productos
                    .Where(p => productoIds.Contains(p.ProductoId) && p.Activo)
                    .ToDictionaryAsync(p => p.ProductoId, ct);
                var ofertasVigentes = await _ofertaQueryService.ObtenerOfertasVigentesAsync(productoIds, ct);

                foreach (var itemDto in itemsAgrupados)
                {
                    // Guardamos el snapshot del pedido, pero el stock se reservará recién cuando el pago sea aprobado.
                    if (!productosPorId.TryGetValue(itemDto.ProductoId, out var producto))
                        throw new ProductoNoEncontradoException("Uno de los productos del carrito ya no está disponible.");

                    // Precio efectivo del cobro: misma regla que vio el cliente
                    // en carrito/checkout — mejor oferta vigente ?? precio de lista.
                    ofertasVigentes.TryGetValue(producto.ProductoId, out var oferta);

                    pedido.DetallesPedido.Add(new DetallePedido
                    {
                        ProductoId = producto.ProductoId,
                        Cantidad = itemDto.Cantidad,
                        PrecioUnitario = oferta?.PrecioOferta ?? producto.Precio,
                        Producto = producto // Importante para que el PaymentService tenga el nombre
                    });
                }

                // Canje de gift card: el monto aplicable se calcula contra el total
                // real (subtotal con ofertas + envío re-cotizado), nunca contra lo
                // que mandó el POST. El débito real lo hace el claim del servicio.
                var subtotal = pedido.DetallesPedido.Sum(d => d.Cantidad * d.PrecioUnitario);
                var total = subtotal + pedido.CostoEnvio;
                TarjetaRegalo? tarjeta = null;
                decimal montoConTarjeta = 0;

                if (!string.IsNullOrWhiteSpace(dto.CodigoTarjetaRegalo))
                {
                    var codigo = CodigoTarjetaRegalo.Normalizar(dto.CodigoTarjetaRegalo);
                    tarjeta = codigo is null
                        ? null
                        : await _context.TarjetasRegalo.FirstOrDefaultAsync(t => t.Codigo == codigo, ct);

                    if (tarjeta is null || !tarjeta.EstaVigente(DateTime.Now))
                        throw new TarjetaRegaloNoDisponibleException("La tarjeta de regalo no está disponible.");

                    montoConTarjeta = Math.Min(tarjeta.Saldo, total);
                    pedido.TarjetaRegaloId = tarjeta.TarjetaRegaloId;
                    pedido.MontoConTarjetaRegalo = montoConTarjeta;

                    // Cobertura total: no pasa por pasarela. El pedido nace pagado
                    // y en preparación, con la reserva de stock en la misma transacción.
                    if (montoConTarjeta == total && total > 0)
                    {
                        pedido.MetodoPago = MetodoPago.TarjetaRegalo;
                        pedido.EstadoPago = EstadoPago.Aprobado;
                        pedido.Estado = EstadoPedido.EnPreparacion;
                        pedido.FechaEnPreparacion = DateTime.Now;
                    }
                }

                _context.Pedidos.Add(pedido);
                await _context.SaveChangesAsync(ct);

                if (montoConTarjeta > 0)
                {
                    if (pedido.EstadoPago == EstadoPago.Aprobado)
                    {
                        var reservaStockExitosa = await ReservaDeStock.ReservarAsync(_context, _logger, pedido, ct);
                        if (!reservaStockExitosa)
                            throw new StockInsuficienteException("No hay stock suficiente para completar el pedido.");

                        foreach (var detalle in pedido.DetallesPedido)
                        {
                            _movimientoStockCommandService.GenerarMovimiento(
                                detalle.Producto,
                                -detalle.Cantidad,
                                TipoMovimiento.SalidaVenta,
                                pedido.PedidoId,
                                $"Venta confirmada con tarjeta de regalo en Pedido #{pedido.PedidoId}");
                        }
                    }

                    await _tarjetaRegaloCommandService.AplicarCanjeAsync(
                        tarjeta!.TarjetaRegaloId, pedido.PedidoId, montoConTarjeta, ct);

                    // Cobertura total: el pedido nació pagado con la gift card sin
                    // pasar por pasarela. El evento de venta entra en la misma
                    // transacción que el débito del pasivo y la reserva de stock.
                    if (pedido.EstadoPago == EstadoPago.Aprobado)
                    {
                        OutboxDeEventos.EncolarPagoAprobado(_context, pedido, subtotal, total);
                        await _context.SaveChangesAsync(ct);
                    }
                }

                await transaction.CommitAsync(ct);

                // RECARGAMOS EL PEDIDO CON SUS INCLUDES
                var pedidoCompleto = await _context.Pedidos
                    .Include(p => p.Usuario) // Traemos los datos del usuario (Email)
                    .Include(p => p.DetallesPedido)
                        .ThenInclude(d => d.Producto) // Traemos los datos del producto (Nombre)
                    .FirstOrDefaultAsync(p => p.PedidoId == pedido.PedidoId, ct);

                if (pedidoCompleto == null) throw new InvalidOperationException("El pedido no se pudo recuperar tras crearse.");

                return new PedidoPagoDto
                {
                    PedidoId = pedidoCompleto.PedidoId,
                    EmailUsuario = pedidoCompleto.Usuario.Email,
                    NombreUsuario = pedidoCompleto.Usuario.Nombre,
                    // La preferencia de MercadoPago suma el ítem "Envío" cuando
                    // CostoEnvio > 0: el cobro matchea el total (subtotal + envío)
                    // que valida ConfirmarPagoAsync.
                    CostoEnvio = pedidoCompleto.CostoEnvio,
                    MontoConTarjetaRegalo = pedidoCompleto.MontoConTarjetaRegalo,
                    Items = pedidoCompleto.DetallesPedido.Select(d => new ItemPagoDto
                    {
                        Nombre = d.Producto.Nombre,
                        Cantidad = d.Cantidad,
                        PrecioUnitario = d.PrecioUnitario
                    }).ToList()
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al crear el pedido.");
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public void EncolarConfirmacionPedido(PedidoPagoDto pedido)
        {
            // Hangfire persistente y con reintentos: la confirmación se encola
            // cuando el flujo del checkout ya decidió que el pedido sigue en pie.
            var total = pedido.Items.Sum(i => i.Cantidad * i.PrecioUnitario) + pedido.CostoEnvio;

            BackgroundJob.Enqueue<IEmailService>(x => x.EnviarConfirmacionPedidoAsync(
                pedido.EmailUsuario,
                pedido.NombreUsuario,
                pedido.PedidoId,
                total
            ));
        }
    }
}
