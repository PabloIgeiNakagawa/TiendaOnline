using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.MovimientosStock.Commands;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Outbox;
using TiendaOnline.Infrastructure.Services.TarjetasRegalo;

namespace TiendaOnline.Infrastructure.Services.Pedidos
{
    public class ConfirmacionPagoService : IConfirmacionPagoService
    {
        private readonly TiendaContext _context;
        private readonly IMovimientoStockCommandService _movimientoStockCommandService;
        private readonly ITarjetaRegaloCommandService _tarjetaRegaloCommandService;
        private readonly ILogger<ConfirmacionPagoService> _logger;

        public ConfirmacionPagoService(
            TiendaContext context,
            IMovimientoStockCommandService movimientoStockCommandService,
            ITarjetaRegaloCommandService tarjetaRegaloCommandService,
            ILogger<ConfirmacionPagoService> logger)
        {
            _context = context;
            _movimientoStockCommandService = movimientoStockCommandService;
            _tarjetaRegaloCommandService = tarjetaRegaloCommandService;
            _logger = logger;
        }

        public async Task<ResultadoPago> ConfirmarPagoAsync(InfoPagoDto infoPago, CancellationToken ct = default)
        {
            using var transaction = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                var pedido = await _context.Pedidos
                    .Include(p => p.Usuario)
                    .Include(p => p.DetallesPedido)
                        .ThenInclude(d => d.Producto)
                    .FirstOrDefaultAsync(p => p.PedidoId == infoPago.PedidoId, ct);

                if (pedido == null)
                {
                    _logger.LogWarning("No se encontró el pedido {PedidoId} para confirmar pago.", infoPago.PedidoId);
                    return ResultadoPago.Fallo(MotivoPago.PedidoNoEncontrado);
                }

                decimal subtotal = pedido.DetallesPedido.Sum(d => d.Cantidad * d.PrecioUnitario);
                decimal totalCalculado = subtotal + pedido.CostoEnvio;
                // Lo que efectivamente cobra la pasarela: el total menos la parte
                // cubierta por gift card (ya debitada al crear el pedido).
                decimal montoACobrar = totalCalculado - pedido.MontoConTarjetaRegalo;
                var estadoNormalizado = infoPago.Estado?.Trim().ToLowerInvariant();
                var pedidoVencido = pedido.EstaVencido();

                // Seguridad: solo validamos monto cuando el pago viene efectivamente aprobado.
                if (estadoNormalizado == "approved" && Math.Abs(infoPago.MontoPagado - montoACobrar) > 0.01m)
                {
                    _logger.LogWarning("Mismatch de montos en pedido {PedidoId}. MP: {MontoMP}, Sistema: {MontoSistema} (Subtotal: {Subtotal}, Envío: {Envio}, GiftCard: {GiftCard}), TransaccionId: {TransaccionId}",
                        infoPago.PedidoId, infoPago.MontoPagado, montoACobrar, subtotal, pedido.CostoEnvio, pedido.MontoConTarjetaRegalo, infoPago.TransaccionId);
                    return ResultadoPago.Fallo(MotivoPago.MontoNoCoincide);
                }

                bool resultadoEfectivo = false;
                string? tipoEmailAEnviar = null;
                TarjetaRegaloDto? tarjetaRepuesta = null;
                var nombreCompletoUsuario = string.Join(" ", new[] { pedido.Usuario.Nombre, pedido.Usuario.Apellido }
                    .Where(x => !string.IsNullOrWhiteSpace(x)));

                switch (estadoNormalizado)
                {
                    case "approved":
                        if (pedido.EstadoPago == EstadoPago.Aprobado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba aprobado. Ignorando.", infoPago.PedidoId);
                            return ResultadoPago.ExitoYaConfirmado();
                        }
                        if (pedidoVencido)
                        {
                            _logger.LogWarning("El pedido {PedidoId} ya venció. Ignorando aprobación tardía. Transacción: {TransaccionId}",
                                infoPago.PedidoId, infoPago.TransaccionId);
                            return ResultadoPago.Fallo(MotivoPago.PedidoVencido);
                        }

                        if (pedido.Estado == EstadoPedido.Cancelado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba cancelado. Ignorando aprobación tardía.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Reembolsado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba reembolsado. Ignorando aprobación tardía.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Los guards de arriba son lecturas: dos confirmaciones simultáneas
                        // (webhook + reintentos del pago) pueden pasarlas ambas, reservar el
                        // stock dos veces y encolar dos emails de "aprobado". El UPDATE
                        // condicional hace el check y la escritura en la misma instrucción;
                        // 0 filas = otro request ya cambió el pedido y el motivo se mapea
                        // desde su estado real, sin tocar stock.
                        var fechaLimiteAprobacion = DateTime.Now.Subtract(Pedido.TiempoMaximoPagoPendiente);
                        var filasAprobado = await _context.Pedidos
                            .Where(p => p.PedidoId == pedido.PedidoId
                                && p.EstadoPago == EstadoPago.Pendiente
                                && p.Estado != EstadoPedido.Cancelado
                                && p.FechaPedido > fechaLimiteAprobacion)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(p => p.EstadoPago, EstadoPago.Aprobado)
                                .SetProperty(p => p.Estado, EstadoPedido.EnPreparacion)
                                .SetProperty(p => p.FechaEnPreparacion, DateTime.Now)
                                .SetProperty(p => p.TransaccionPagoId, infoPago.TransaccionId), ct);

                        if (filasAprobado == 0)
                        {
                            return await ResolverMotivoDeCarreraAsync(pedido.PedidoId, ct);
                        }

                        // La escritura ganó la transición: este request es el responsable
                        // de la aprobación y de la reserva por ítem que sigue (atómica).
                        var reservaStockExitosa = await ReservaDeStock.ReservarAsync(_context, _logger, pedido, ct);
                        if (!reservaStockExitosa)
                        {
                            await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                            return ResultadoPago.Fallo(MotivoPago.StockInsuficiente);
                        }

                        foreach (var detalle in pedido.DetallesPedido.Where(d => d.Producto != null))
                        {
                            _movimientoStockCommandService.GenerarMovimiento(
                                detalle.Producto!,
                                -detalle.Cantidad,
                                TipoMovimiento.SalidaVenta,
                                pedido.PedidoId,
                                $"Venta confirmada por pago aprobado en Pedido #{pedido.PedidoId}"
                            );
                        }

                        // Guardia: estas cuatro líneas DEBEN espejar exactamente el
                        // claim de arriba. La entidad quedó tracked con los valores
                        // previos y el SaveChanges de abajo re-escribe lo que ella
                        // diga: si un editor deja de espejar el claim acá, revierte
                        // en silencio lo que el UPDATE condicional ya escribió.
                        pedido.EstadoPago = EstadoPago.Aprobado;
                        pedido.Estado = EstadoPedido.EnPreparacion;
                        pedido.FechaEnPreparacion = DateTime.Now;
                        pedido.TransaccionPagoId = infoPago.TransaccionId;
                        resultadoEfectivo = true;
                        tipoEmailAEnviar = "aprobado";
                        // Evento de dinero para el ledger: mismo commit que la aprobación.
                        OutboxDeEventos.EncolarPagoAprobado(_context, pedido, subtotal, totalCalculado);
                        break;

                    case "rejected":
                    case "declined":
                        if (pedido.Estado == EstadoPedido.Cancelado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba cancelado. Ignorando rechazo posterior.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Rechazado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba rechazado. Ignorando.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Reembolsado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba reembolsado. Ignorando rechazo posterior.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Aprobado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba aprobado. Ignorando rechazo posterior.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Claim condicional (mismo patrón que la aprobación): dos
                        // señales simultáneas no pueden pisarse la transacción ni
                        // encolar dos avisos; el perdedor corta sin tocar nada.
                        var filasRechazado = await _context.Pedidos
                            .Where(p => p.PedidoId == pedido.PedidoId
                                && p.EstadoPago == EstadoPago.Pendiente
                                && p.Estado != EstadoPedido.Cancelado)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(p => p.EstadoPago, EstadoPago.Rechazado)
                                .SetProperty(p => p.TransaccionPagoId, infoPago.TransaccionId), ct);

                        if (filasRechazado == 0)
                        {
                            _logger.LogInformation("El pedido {PedidoId} cambió de estado durante el rechazo: otro request ya lo procesó.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Espejo del claim en la entidad tracked: el SaveChanges de
                        // abajo re-escribe lo que la entidad diga.
                        pedido.EstadoPago = EstadoPago.Rechazado;
                        pedido.TransaccionPagoId = infoPago.TransaccionId;
                        resultadoEfectivo = true;
                        tipoEmailAEnviar = "rechazado";
                        break;

                    case "cancelled":
                        if (pedido.Estado == EstadoPedido.Cancelado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba cancelado. Ignorando.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Reembolsado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba reembolsado. Ignorando cancelación posterior.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago == EstadoPago.Aprobado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba aprobado. Ignorando cancelación posterior.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Cancelar un pago rechazado antes sigue siendo válido (el
                        // pedido queda Cancelado); lo que no puede tocar es un pedido
                        // ya cancelado, aprobado o reembolsado.
                        var filasCancelado = await _context.Pedidos
                            .Where(p => p.PedidoId == pedido.PedidoId
                                && p.Estado != EstadoPedido.Cancelado
                                && p.EstadoPago != EstadoPago.Aprobado
                                && p.EstadoPago != EstadoPago.Reembolsado)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(p => p.EstadoPago, EstadoPago.Rechazado)
                                .SetProperty(p => p.Estado, EstadoPedido.Cancelado)
                                .SetProperty(p => p.FechaCancelado, DateTime.Now)
                                .SetProperty(p => p.TransaccionPagoId, infoPago.TransaccionId), ct);

                        if (filasCancelado == 0)
                        {
                            _logger.LogInformation("El pedido {PedidoId} cambió de estado durante la cancelación: otro request ya lo procesó.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Espejo del claim en la entidad tracked.
                        pedido.EstadoPago = EstadoPago.Rechazado;
                        pedido.Estado = EstadoPedido.Cancelado;
                        pedido.FechaCancelado = DateTime.Now;
                        pedido.TransaccionPagoId = infoPago.TransaccionId;

                        // La parte de gift card ya se había debitado al crear el
                        // pedido: cancelar la compra la devuelve a la tarjeta.
                        if (pedido.TarjetaRegaloId.HasValue && pedido.MontoConTarjetaRegalo > 0)
                        {
                            tarjetaRepuesta = await _tarjetaRegaloCommandService.RevertirCanjeAsync(
                                pedido.TarjetaRegaloId.Value, pedido.PedidoId, pedido.MontoConTarjetaRegalo, ct);
                        }

                        resultadoEfectivo = true;
                        tipoEmailAEnviar = "rechazado";
                        break;

                    case "refunded":
                    case "charged_back":
                        if (pedido.EstadoPago == EstadoPago.Reembolsado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} ya estaba reembolsado. Ignorando.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        if (pedido.EstadoPago != EstadoPago.Aprobado)
                        {
                            _logger.LogInformation("El pedido {PedidoId} no estaba aprobado. Ignorando reembolso para estado {EstadoPago}.", infoPago.PedidoId, pedido.EstadoPago);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // El reembolso también es plata: mismo claim condicional que
                        // la aprobación. Dos webhooks simultáneos (o el reintento de
                        // MP) no pueden reembolsar dos veces ni devolver el stock dos
                        // veces; el perdedor corta sin tocar nada.
                        var filasReembolsado = await _context.Pedidos
                            .Where(p => p.PedidoId == pedido.PedidoId
                                && p.EstadoPago == EstadoPago.Aprobado)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(p => p.EstadoPago, EstadoPago.Reembolsado)
                                .SetProperty(p => p.TransaccionPagoId, infoPago.TransaccionId), ct);

                        if (filasReembolsado == 0)
                        {
                            _logger.LogInformation("El pedido {PedidoId} cambió de estado durante el reembolso: otro request ya lo procesó.", infoPago.PedidoId);
                            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
                        }

                        // Un pedido en preparación tiene el stock reservado: el
                        // reembolso lo cancela y devuelve las unidades, igual que la
                        // cancelación del panel. Enviado/Entregado no se tocan acá:
                        // la mercadería ya salió y la devolución la procesa el admin.
                        var estadoPostClaim = await _context.Pedidos
                            .AsNoTracking()
                            .Where(p => p.PedidoId == pedido.PedidoId)
                            .Select(p => p.Estado)
                            .FirstAsync(ct);

                        var canceladoPorReembolso = false;
                        if (estadoPostClaim == EstadoPedido.EnPreparacion)
                        {
                            var filasCanceladoPorReembolso = await _context.Pedidos
                                .Where(p => p.PedidoId == pedido.PedidoId && p.Estado == EstadoPedido.EnPreparacion)
                                .ExecuteUpdateAsync(s => s
                                    .SetProperty(p => p.Estado, EstadoPedido.Cancelado)
                                    .SetProperty(p => p.FechaCancelado, DateTime.Now), ct);

                            canceladoPorReembolso = filasCanceladoPorReembolso > 0;
                        }

                        if (canceladoPorReembolso)
                        {
                            var movimientosADevolver = new List<(Producto? Producto, int Cantidad)>();
                            foreach (var detalle in pedido.DetallesPedido)
                            {
                                var filasDevueltas = await _context.Productos
                                    .Where(p => p.ProductoId == detalle.ProductoId)
                                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + detalle.Cantidad), ct);

                                if (filasDevueltas == 0)
                                {
                                    _logger.LogWarning("No se pudo devolver stock del producto {ProductoId} por el reembolso del pedido {PedidoId}.", detalle.ProductoId, pedido.PedidoId);
                                    continue;
                                }

                                movimientosADevolver.Add((detalle.Producto, detalle.Cantidad));
                            }

                            foreach (var movimiento in movimientosADevolver)
                            {
                                if (movimiento.Producto == null) continue;

                                _movimientoStockCommandService.GenerarMovimiento(
                                    movimiento.Producto,
                                    movimiento.Cantidad,
                                    TipoMovimiento.CancelacionPedido,
                                    pedido.PedidoId,
                                    $"Devolución por reembolso de MercadoPago del Pedido #{pedido.PedidoId}");
                            }

                            _logger.LogInformation("Pedido {PedidoId} cancelado por reembolso de MercadoPago; stock devuelto.", pedido.PedidoId);
                        }

                        // Espejo del claim en la entidad tracked: el SaveChanges de
                        // abajo re-escribe lo que la entidad diga.
                        pedido.EstadoPago = EstadoPago.Reembolsado;
                        pedido.TransaccionPagoId = infoPago.TransaccionId;
                        if (canceladoPorReembolso)
                        {
                            pedido.Estado = EstadoPedido.Cancelado;
                            pedido.FechaCancelado = DateTime.Now;
                        }

                        // El contra-asiento del reembolso repone el pasivo de la gift
                        // card: el saldo vuelve a la tarjeta en la misma transacción.
                        if (pedido.TarjetaRegaloId.HasValue && pedido.MontoConTarjetaRegalo > 0)
                        {
                            tarjetaRepuesta = await _tarjetaRegaloCommandService.RevertirCanjeAsync(
                                pedido.TarjetaRegaloId.Value, pedido.PedidoId, pedido.MontoConTarjetaRegalo, ct);
                        }

                        resultadoEfectivo = true;
                        tipoEmailAEnviar = "reembolsado";
                        // Devolución que nace en MercadoPago (webhook): contra-asiento
                        // en el ledger con el mismo EventoId idempotente.
                        OutboxDeEventos.EncolarPagoReembolsado(_context, pedido, totalCalculado, EventosTesoreria.MotivoDevolucionMp);
                        break;
                }

                if (!resultadoEfectivo)
                {
                    // Estado de MP no mapeado a una transición (o señal vacía): no se toca nada.
                    return ResultadoPago.Fallo(MotivoPago.EstadoNoManejado);
                }

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                // Si la tarjeta original estaba anulada, la reversión creó una
                // nueva con su código: el aviso sale recién con el commit hecho.
                if (tarjetaRepuesta is not null)
                {
                    TarjetaRegaloEmails.Encolar(tarjetaRepuesta, new[] { tarjetaRepuesta.Codigo });
                }

                // Emails: se encolan recién DESPUÉS del commit.
                // Si el commit falla, el cliente no debe recibir "pago aprobado"
                // por un pedido que quedó sin confirmar en la base.
                switch (tipoEmailAEnviar)
                {
                    case "aprobado":
                        BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPagoExitosoAsync(
                            pedido.Usuario.Email,
                            nombreCompletoUsuario,
                            pedido.PedidoId,
                            totalCalculado));
                        break;

                    case "rechazado":
                        BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPagoRechazadoAsync(
                            pedido.Usuario.Email,
                            nombreCompletoUsuario,
                            pedido.PedidoId,
                            totalCalculado));
                        break;

                    case "reembolsado":
                        BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPagoReembolsadoAsync(
                            pedido.Usuario.Email,
                            nombreCompletoUsuario,
                            pedido.PedidoId,
                            totalCalculado));
                        break;
                }

                _logger.LogInformation("Pedido {PedidoId} procesado con estado MP: {Estado}. Transacción: {TransaccionId}",
                    infoPago.PedidoId, estadoNormalizado, infoPago.TransaccionId);
                return ResultadoPago.Exito();
            }
            catch (Exception ex)
            {
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                _logger.LogError(ex, "Error al procesar el pago del pedido {PedidoId}", infoPago.PedidoId);
                throw;
            }
        }

        public async Task<PedidoPagoDto?> ObtenerDatosParaPagoAsync(int pedidoId, CancellationToken ct = default)
        {
            var pedido = await _context.Pedidos
                .Include(p => p.Usuario)
                .Include(p => p.DetallesPedido)
                    .ThenInclude(d => d.Producto)
                .FirstOrDefaultAsync(p => p.PedidoId == pedidoId, ct);

            if (pedido == null) return null;

            if (pedido.EstadoPago == EstadoPago.Aprobado)
                throw new PedidoNoCancelableException("Este pedido ya ha sido pagado.");

            if (pedido.EstadoPago == EstadoPago.Reembolsado)
                throw new PedidoNoCancelableException("Este pedido ya fue reembolsado: no admite nuevos pagos.");

            if (pedido.Estado == EstadoPedido.Cancelado || pedido.EstaVencido())
                throw new PedidoNoCancelableException("Este pedido ya no admite nuevos intentos de pago.");

            return new PedidoPagoDto
            {
                PedidoId = pedido.PedidoId,
                EmailUsuario = pedido.Usuario.Email,
                NombreUsuario = pedido.Usuario.Nombre,
                // El reintento arma la preferencia con el ítem de envío: mismo total
                // (subtotal + envío) que la creación, el que valida ConfirmarPagoAsync.
                CostoEnvio = pedido.CostoEnvio,
                MontoConTarjetaRegalo = pedido.MontoConTarjetaRegalo,
                Items = pedido.DetallesPedido.Select(d => new ItemPagoDto
                {
                    Nombre = d.Producto.Nombre,
                    Cantidad = d.Cantidad,
                    PrecioUnitario = d.PrecioUnitario
                }).ToList()
            };
        }

        /// <summary>
        /// Motivo del resultado cuando el UPDATE condicional de la aprobación
        /// perdió la carrera: el estado real sale del snapshot compartido
        /// EstadoRealDelPedido (la entidad del request perdedor quedó
        /// desactualizada). Pedido ya aprobado → YaConfirmado (un reintento
        /// repetido no repite la reserva); vencido → PedidoVencido; cualquier
        /// otro estado → EstadoIncoherente.
        /// </summary>
        private async Task<ResultadoPago> ResolverMotivoDeCarreraAsync(int pedidoId, CancellationToken ct)
        {
            var estadoReal = await EstadoRealDelPedido.LeerAsync(_context, pedidoId, ct);

            if (estadoReal == null)
            {
                _logger.LogWarning("El pedido {PedidoId} desapareció durante la carrera de confirmación.", pedidoId);
                return ResultadoPago.Fallo(MotivoPago.PedidoNoEncontrado);
            }

            if (estadoReal.EstadoPago == EstadoPago.Aprobado)
                return ResultadoPago.ExitoYaConfirmado();

            if (estadoReal.FechaPedido <= DateTime.Now.Subtract(Pedido.TiempoMaximoPagoPendiente))
                return ResultadoPago.Fallo(MotivoPago.PedidoVencido);

            _logger.LogInformation(
                "Llegó una aprobación tardía al pedido {PedidoId} en estado {EstadoPago}/{Estado}: se descarta (EstadoIncoherente).",
                pedidoId, estadoReal.EstadoPago, estadoReal.Estado);
            return ResultadoPago.Fallo(MotivoPago.EstadoIncoherente);
        }
    }
}
