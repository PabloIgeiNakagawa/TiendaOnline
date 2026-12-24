using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.MovimientosStock.Commands;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Outbox;
using TiendaOnline.Infrastructure.Services.TarjetasRegalo;

namespace TiendaOnline.Infrastructure.Services.Pedidos
{
    public class EstadosPedidoService : IEstadosPedidoService
    {
        private readonly TiendaContext _context;
        private readonly IMovimientoStockCommandService _movimientoStockCommandService;
        private readonly ITarjetaRegaloCommandService _tarjetaRegaloCommandService;
        private readonly IAuditoriaWriter _auditoriaWriter;
        private readonly ILogger<EstadosPedidoService> _logger;

        public EstadosPedidoService(
            TiendaContext context,
            IMovimientoStockCommandService movimientoStockCommandService,
            ITarjetaRegaloCommandService tarjetaRegaloCommandService,
            IAuditoriaWriter auditoriaWriter,
            ILogger<EstadosPedidoService> logger)
        {
            _context = context;
            _movimientoStockCommandService = movimientoStockCommandService;
            _tarjetaRegaloCommandService = tarjetaRegaloCommandService;
            _auditoriaWriter = auditoriaWriter;
            _logger = logger;
        }

        public async Task PedidoEnviadoAsync(int pedidoId, CancellationToken ct = default)
        {
            // La transición y su fila de auditoría comparten transacción: no puede
            // quedar un pedido enviado sin el registro de quién lo hizo.
            using var transaction = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                // Guard por escritura: el UPDATE condicional adjudica la transición
                // una sola vez; 0 filas = otro request ya cambió el estado y se
                // informa con el estado real, sin re-escribir encima de él.
                var fechaEnvio = DateTime.Now;
                var filasEnviado = await _context.Pedidos
                    .Where(p => p.PedidoId == pedidoId && p.Estado == EstadoPedido.EnPreparacion)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Estado, EstadoPedido.Enviado)
                        .SetProperty(p => p.FechaEnvio, fechaEnvio), ct);

                if (filasEnviado == 0)
                {
                    var estadoReal = await EstadoRealDelPedido.LeerAsync(_context, pedidoId, ct);
                    if (estadoReal == null) throw new PedidoNoEncontradoException("Pedido no encontrado.");

                    throw new PedidoNoCancelableException($"El pedido no se puede enviar porque no está en preparación (Estado actual: {estadoReal.Estado}).");
                }

                _auditoriaWriter.Registrar(
                    "Envió Pedido",
                    nameof(Pedido),
                    pedidoId.ToString(),
                    new { Estado = EstadoPedido.EnPreparacion },
                    new { Estado = EstadoPedido.Enviado, FechaEnvio = fechaEnvio });

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception)
            {
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public async Task PedidoEntregadoAsync(int pedidoId, CancellationToken ct = default)
            => await EntregarAsync(pedidoId, null, ct);

        public async Task PedidoEntregadoPorRepartidorAsync(int pedidoId, int repartidorId, CancellationToken ct = default)
            => await EntregarAsync(pedidoId, repartidorId, ct);

        /// <summary>
        /// Camino único de entrega (reparto y admin). <paramref name="repartidorQueEntrega"/>
        /// null = admin: entrega cualquier pedido Enviado. Con id = reparto: solo un
        /// pedido sin asignar (lo toma en el mismo claim) o ya asignado a él.
        /// </summary>
        private async Task EntregarAsync(int pedidoId, int? repartidorQueEntrega, CancellationToken ct)
        {
            // Datos del aviso: se leen antes del claim y sin tracking, la
            // transición no los modifica. El guard de estado vive en el claim.
            var aviso = await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.PedidoId == pedidoId)
                .Select(p => new { Email = p.Usuario.Email, p.Usuario.Nombre, p.Usuario.Apellido, p.RepartidorId })
                .FirstOrDefaultAsync(ct);

            using var transaction = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                var fechaEntrega = DateTime.Now;
                var pedidosEntregables = _context.Pedidos
                    .Where(p => p.PedidoId == pedidoId && p.Estado == EstadoPedido.Enviado);

                if (repartidorQueEntrega.HasValue)
                {
                    pedidosEntregables = pedidosEntregables.Where(p =>
                        p.RepartidorId == null || p.RepartidorId == repartidorQueEntrega.Value);
                }

                var filasEntregado = await pedidosEntregables
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Estado, EstadoPedido.Entregado)
                        .SetProperty(p => p.FechaEntrega, fechaEntrega)
                        .SetProperty(p => p.RepartidorId, p => repartidorQueEntrega ?? p.RepartidorId), ct);

                if (filasEntregado == 0)
                {
                    var estadoReal = await EstadoRealDelPedido.LeerAsync(_context, pedidoId, ct);
                    if (estadoReal == null) throw new PedidoNoEncontradoException("Pedido no encontrado.");

                    if (repartidorQueEntrega.HasValue
                        && estadoReal.Estado == EstadoPedido.Enviado
                        && estadoReal.RepartidorId != repartidorQueEntrega)
                    {
                        throw new PedidoNoAsignableException("Otro repartidor ya tomó este pedido.");
                    }

                    throw new PedidoNoCancelableException($"No se puede entregar: el pedido aún figura como {estadoReal.Estado}.");
                }

                // Sin entregas en curso no hay mapa que mostrar: la última
                // posición del repartidor se borra junto con el cierre del pedido.
                var repartidorDeLaEntrega = repartidorQueEntrega ?? aviso?.RepartidorId;
                if (repartidorDeLaEntrega.HasValue)
                {
                    await UbicacionDeRepartidor.LimpiarSiSinEntregasAsync(_context, repartidorDeLaEntrega.Value, ct);
                }

                _auditoriaWriter.Registrar(
                    "Entregó Pedido",
                    nameof(Pedido),
                    pedidoId.ToString(),
                    new { Estado = EstadoPedido.Enviado },
                    new { Estado = EstadoPedido.Entregado, FechaEntrega = fechaEntrega });

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception)
            {
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }

            // La entrega la marca el reparto (rol Repartidor) o el admin desde el panel;
            // ambos comparten este mismo caso de uso con los mismos guards.
            // Email del ganador del claim, recién después del commit: el que
            // pierde un doble click no encola un segundo aviso de entrega.
            var nombreCompletoUsuario = string.Join(" ", new[] { aviso?.Nombre, aviso?.Apellido }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            // Email tras la escritura (mismo orden que las transiciones de dinero): el
            // cliente se entera de que su pedido llegó pase lo que pase después.
            BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPedidoEntregadoAsync(
                aviso!.Email, nombreCompletoUsuario, pedidoId));
        }

        public async Task<bool> PedidoCanceladoAsync(int pedidoId, CancellationToken ct = default)
        {
            using var transaction = await _context.Database.BeginTransactionAsync(ct);
            TarjetaRegaloDto? tarjetaRepuesta = null;

            try
            {
                // Traemos el pedido con sus detalles y su dueño: el Usuario alimenta
                // el aviso de reembolso, los detalles la devolución de stock.
                var pedido = await _context.Pedidos
                    .Include(p => p.Usuario)
                    .Include(p => p.DetallesPedido)
                        .ThenInclude(dp => dp.Producto) // Traemos el producto para devolverle el stock
                    .FirstOrDefaultAsync(p => p.PedidoId == pedidoId, ct);

                if (pedido == null) throw new PedidoNoEncontradoException("Pedido no encontrado.");

                if (pedido.Estado == EstadoPedido.Cancelado)
                    throw new PedidoNoCancelableException("El pedido ya estaba cancelado.");

                if (pedido.Estado == EstadoPedido.Entregado)
                    throw new PedidoNoCancelableException("No se puede cancelar un pedido que ya ha sido entregado.");

                if (pedido.Estado == EstadoPedido.Enviado)
                    throw new PedidoNoCancelableException("El pedido ya fue enviado, debe procesarse como devolución.");

                // Dos cancelaciones simultáneas (doble click del admin) pueden pasar
                // dos veces la verificación de estado y devolver el stock dos veces
                // (dos movimientos de CancelacionPedido, stock inflado). El UPDATE
                // condicional garantiza que un solo request ejecuta la cancelación y
                // su devolución; el que pierde corta con el estado real.
                var filasCancelado = await _context.Pedidos
                    .Where(p => p.PedidoId == pedidoId
                        && (p.Estado == EstadoPedido.Nuevo || p.Estado == EstadoPedido.EnPreparacion))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Estado, EstadoPedido.Cancelado)
                        .SetProperty(p => p.FechaCancelado, DateTime.Now), ct);

                if (filasCancelado == 0)
                {
                    var estadoReal = await EstadoRealDelPedido.LeerAsync(_context, pedidoId, ct);
                    if (estadoReal == null) throw new PedidoNoEncontradoException("Pedido no encontrado.");

                    throw new PedidoNoCancelableException(estadoReal.Estado switch
                    {
                        EstadoPedido.Cancelado => "El pedido ya estaba cancelado.",
                        EstadoPedido.Entregado => "No se puede cancelar un pedido que ya ha sido entregado.",
                        EstadoPedido.Enviado => "El pedido ya fue enviado, debe procesarse como devolución.",
                        // El caso "pedido borrado entre medias" cae en el default: no se
                        // puede describir el estado real de algo que ya no existe.
                        _ => "El pedido ya no se puede cancelar."
                    });
                }

                // El EstadoPago que decide la devolución se lee recién después del
                // UPDATE condicional, dentro de la misma transacción: si un pago
                // aprueba en paralelo, la carrera queda cerrada antes de decidir la
                // devolución — una lectura previa podría mostrar pendiente aunque
                // el pedido ya estuviera cobrado y silenciar su devolución de stock.
                var estadoPagoReal = await _context.Pedidos
                    .Where(p => p.PedidoId == pedidoId)
                    .Select(p => p.EstadoPago)
                    .FirstAsync(ct);
                var debeDevolverStock = estadoPagoReal == EstadoPago.Aprobado || estadoPagoReal == EstadoPago.Reembolsado;
                var reembolsoPorEstaCancelacion = estadoPagoReal == EstadoPago.Aprobado;

                if (debeDevolverStock)
                {
                    // El producto ya viene con los detalles (Include): no hace falta
                    // releerlo para registrar el movimiento.
                    var movimientosARegistrar = new List<(Producto? Producto, int Cantidad)>();

                    foreach (var detalle in pedido.DetallesPedido)
                    {
                        var filasAfectadas = await _context.Productos
                            .Where(p => p.ProductoId == detalle.ProductoId)
                            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + detalle.Cantidad), ct);

                        if (filasAfectadas == 0)
                        {
                            _logger.LogWarning("No se pudo devolver stock para producto {ProductoId}. Puede que haya sido eliminado.", detalle.ProductoId);
                            continue;
                        }

                        movimientosARegistrar.Add((detalle.Producto, detalle.Cantidad));
                    }

                    foreach (var mov in movimientosARegistrar)
                    {
                        if (mov.Producto == null) continue;

                        _movimientoStockCommandService.GenerarMovimiento(
                            mov.Producto,
                            mov.Cantidad,
                            TipoMovimiento.CancelacionPedido,
                            pedido.PedidoId,
                            $"Devolución por cancelación de Pedido #{pedido.PedidoId}"
                        );
                    }
                }

                // Guardia: estas tres líneas DEBEN espejar el claim de arriba (y el
                // EstadoPago que el mismo claim dejó a medio escribir): el SaveChanges
                // de abajo re-escribe lo que diga la entidad tracked, y si un editor
                // deja de espejarlo, revierte en silencio lo ya escrito.
                pedido.Estado = EstadoPedido.Cancelado;
                // Si estaba cobrado (o ya reembolsado por MP) el estado del pago no es
                // "Rechazado": el dinero entró y sale — queda Reembolsado, lo que
                // distingue en Reportes un pago devuelto de uno que nunca se concretó.
                // Pendiente/Rechazado (nunca se cobró) siguen en Rechazado.
                pedido.EstadoPago = debeDevolverStock ? EstadoPago.Reembolsado : EstadoPago.Rechazado;
                pedido.FechaCancelado = DateTime.Now;

                // El reembolso es movimiento de dinero: su evento entra en la misma
                // transacción que la cancelación. Si la cancelación no tocó plata
                // (Pendiente/Rechazado), no hay evento: el ledger no mueve nada.
                var totalCalculado = pedido.DetallesPedido.Sum(d => d.Cantidad * d.PrecioUnitario) + pedido.CostoEnvio;
                if (reembolsoPorEstaCancelacion)
                {
                    OutboxDeEventos.EncolarPagoReembolsado(_context, pedido, totalCalculado, EventosTesoreria.MotivoCancelacion);
                }

                // La parte cubierta por gift card vuelve a saldo en la misma
                // transacción: el claim de cancelación garantiza una sola devolución.
                if (pedido.TarjetaRegaloId.HasValue && pedido.MontoConTarjetaRegalo > 0)
                {
                    tarjetaRepuesta = await _tarjetaRegaloCommandService.RevertirCanjeAsync(
                        pedido.TarjetaRegaloId.Value, pedido.PedidoId, pedido.MontoConTarjetaRegalo, ct);
                }

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                // Si la tarjeta original estaba anulada, la reversión creó una
                // nueva con su código: el aviso sale recién con el commit hecho.
                if (tarjetaRepuesta is not null)
                {
                    TarjetaRegaloEmails.Encolar(tarjetaRepuesta, new[] { tarjetaRepuesta.Codigo });
                }

                // Aviso al cliente recién después del commit. Solo cuando el
                // reembolso ocurre por esta cancelación (Aprobado → Reembolsado):
                // si MP ya lo había reembolsado, el cliente ya recibió su aviso.
                if (reembolsoPorEstaCancelacion)
                {
                    var nombreCompletoUsuario = string.Join(" ", new[] { pedido.Usuario!.Nombre, pedido.Usuario.Apellido }
                        .Where(x => !string.IsNullOrWhiteSpace(x)));

                    BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPagoReembolsadoAsync(
                        pedido.Usuario!.Email,
                        nombreCompletoUsuario,
                        pedido.PedidoId,
                        totalCalculado));
                }

                return debeDevolverStock;
            }
            catch (Exception)
            {
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }
    }
}
