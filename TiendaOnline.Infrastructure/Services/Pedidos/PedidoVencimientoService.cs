using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.TarjetasRegalo;

namespace TiendaOnline.Infrastructure.Services.Pedidos
{
    public class PedidoVencimientoService : IPedidoVencimientoService
    {
        private readonly TiendaContext _context;
        private readonly ITarjetaRegaloCommandService _tarjetaRegaloCommandService;
        private readonly IAuditoriaWriter _auditoriaWriter;
        private readonly ILogger<PedidoVencimientoService> _logger;

        public PedidoVencimientoService(
            TiendaContext context,
            ITarjetaRegaloCommandService tarjetaRegaloCommandService,
            IAuditoriaWriter auditoriaWriter,
            ILogger<PedidoVencimientoService> logger)
        {
            _context = context;
            _tarjetaRegaloCommandService = tarjetaRegaloCommandService;
            _auditoriaWriter = auditoriaWriter;
            _logger = logger;
        }

        public async Task<int> CancelarPedidosVencidosAsync()
        {
            // Snapshot proyectado en un solo roundtrip y sin tracking: solo los
            // datos que necesita el aviso (id del pedido + datos del email).
            // Cada candidato se adjudica después con un UPDATE condicional que
            // re-verifica las precondiciones al momento de escribir: leer y
            // guardar directo contra el snapshot permitiría que un pago que
            // aprueba en paralelo termine cancelado encima.
            var fechaLimite = DateTime.Now.Subtract(Pedido.TiempoMaximoPagoPendiente);
            var candidatos = await _context.Pedidos
                .Where(p => p.Estado == EstadoPedido.Nuevo
                    && p.EstadoPago != EstadoPago.Aprobado
                    && p.FechaPedido <= fechaLimite)
                .Select(p => new
                {
                    p.PedidoId,
                    p.EstadoPago,
                    p.TarjetaRegaloId,
                    p.MontoConTarjetaRegalo,
                    Email = p.Usuario.Email,
                    Nombre = p.Usuario.Nombre,
                    Apellido = p.Usuario.Apellido,
                    Total = p.DetallesPedido.Sum(d => d.Cantidad * d.PrecioUnitario) + p.CostoEnvio
                })
                .ToListAsync();

            if (candidatos.Count == 0)
                return 0;

            var emailsVencidos = new List<(string Email, int PedidoId, decimal Total)>();

            foreach (var candidato in candidatos)
            {
                // Cada cancelación y su fila de auditoría comparten transacción:
                // si la auditoría falla, el pedido no queda cancelado sin rastro.
                using var transaction = await _context.Database.BeginTransactionAsync();
                TarjetaRegaloDto? tarjetaRepuesta = null;

                try
                {
                    // El UPDATE condicional repite todas las precondiciones del
                    // snapshot: si entre el snapshot y acá el pedido ganó un pago o
                    // cambió de estado, 0 filas y el pedido queda intacto. El pago
                    // Pendiente pasa a Rechazado; otros estados no-Pendiente
                    // (Rechazado/Reembolsado) se conservan tal cual.
                    var estadoPagoNuevo = candidato.EstadoPago == EstadoPago.Pendiente
                        ? EstadoPago.Rechazado
                        : candidato.EstadoPago;
                    var filas = await _context.Pedidos
                        .Where(p => p.PedidoId == candidato.PedidoId
                            && p.Estado == EstadoPedido.Nuevo
                            && p.EstadoPago != EstadoPago.Aprobado
                            && p.FechaPedido <= fechaLimite)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(p => p.Estado, EstadoPedido.Cancelado)
                            .SetProperty(p => p.FechaCancelado, p => p.FechaCancelado ?? DateTime.Now)
                            .SetProperty(p => p.EstadoPago, p => p.EstadoPago == EstadoPago.Pendiente ? EstadoPago.Rechazado : p.EstadoPago));

                    if (filas == 0)
                    {
                        _logger.LogInformation("El pedido {PedidoId} ya no está cancelable (pudo haberse pagado durante la corrida del job): no se cancela.", candidato.PedidoId);
                        continue;
                    }

                    // El job corre sin sesión: la fila queda marcada como Sistema.
                    _auditoriaWriter.Registrar(
                        "Canceló Pedido por vencimiento",
                        nameof(Pedido),
                        candidato.PedidoId.ToString(),
                        new { Estado = EstadoPedido.Nuevo, EstadoPago = candidato.EstadoPago },
                        new { Estado = EstadoPedido.Cancelado, EstadoPago = estadoPagoNuevo });

                    // Solo el ganador del claim devuelve el saldo de la gift card:
                    // un pago que llegó en paralelo no puede terminar con el canje
                    // revertido dos veces.
                    if (candidato.TarjetaRegaloId.HasValue && candidato.MontoConTarjetaRegalo > 0)
                    {
                        tarjetaRepuesta = await _tarjetaRegaloCommandService.RevertirCanjeAsync(
                            candidato.TarjetaRegaloId.Value, candidato.PedidoId, candidato.MontoConTarjetaRegalo);
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();

                    // Tarjeta repuesta con código nuevo (original anulada): aviso
                    // recién después del commit, como el resto de los emails.
                    if (tarjetaRepuesta is not null)
                    {
                        TarjetaRegaloEmails.Encolar(tarjetaRepuesta, new[] { tarjetaRepuesta.Codigo });
                    }

                    emailsVencidos.Add((candidato.Email, candidato.PedidoId, candidato.Total));
                }
                catch (Exception)
                {
                    await TransaccionSegura.RevertirAsync(transaction, _logger, default);
                    throw;
                }
            }

            // Emails recién DESPUÉS de que la escritura ganó, y por pedido ganado:
            // guardaba que un save fallido dejara avisos de "vencido" encolados para
            // pedidos que quedaron enteros sin cancelar en la base.
            foreach (var e in emailsVencidos)
            {
                var candidato = candidatos.Single(c => c.PedidoId == e.PedidoId);
                var nombreCompletoUsuario = string.Join(" ", new[] { candidato.Nombre, candidato.Apellido }
                    .Where(x => !string.IsNullOrWhiteSpace(x)));

                BackgroundJob.Enqueue<IEmailService>(x => x.EnviarEmailPedidoVencidoAsync(
                    e.Email,
                    nombreCompletoUsuario,
                    e.PedidoId,
                    e.Total));
            }

            _logger.LogInformation("Se cancelaron {Cantidad} pedidos vencidos por falta de pago.", emailsVencidos.Count);
            return emailsVencidos.Count;
        }
    }
}
