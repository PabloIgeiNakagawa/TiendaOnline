using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesoreria.Application.Contabilidad;
using Tesoreria.Application.Eventos;
using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;
using Tesoreria.Infrastructure.Persistence;

namespace Tesoreria.Infrastructure.Services.Eventos
{
    /// <summary>
    /// Ingesta idempotente de eventos de la tienda. Todo pasa en una transacción:
    /// el recibo del evento, el asiento y la proyección del pago se confirman
    /// juntos o no se confirma nada. La idempotencia tiene dos capas: el
    /// EventoId (reintentos del publicador) y el estado económico (un pedido no
    /// se cobra ni se reembolsa dos veces).
    /// </summary>
    public class EventoIngestaService : IEventoIngestaService
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly TesoreriaContext _context;
        private readonly ILogger<EventoIngestaService> _logger;

        public EventoIngestaService(TesoreriaContext context, ILogger<EventoIngestaService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<ResultadoEvento> ProcesarAsync(EventoEntranteDto evento, CancellationToken ct = default)
        {
            if (evento.EventoId == Guid.Empty)
                return ResultadoEvento.Invalido("El evento no trae EventoId.");

            if (string.IsNullOrWhiteSpace(evento.Tipo))
                return ResultadoEvento.Invalido("El evento no trae tipo.");

            if (evento.Payload.ValueKind != JsonValueKind.Object)
                return ResultadoEvento.Invalido("El payload no es un objeto JSON.");

            await using var transaction = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                if (await _context.EventosProcesados.AsNoTracking()
                        .AnyAsync(e => e.EventoId == evento.EventoId, ct))
                {
                    await transaction.RollbackAsync(ct);
                    return ResultadoEvento.Duplicado("El evento ya fue procesado.");
                }

                var resultado = evento.Tipo switch
                {
                    TiposEventoTesoreria.PagoAprobado => await ProcesarPagoAprobadoAsync(evento, ct),
                    TiposEventoTesoreria.PagoReembolsado => await ProcesarPagoReembolsadoAsync(evento, ct),
                    TiposEventoTesoreria.TarjetaRegaloEmitida => await ProcesarTarjetaRegaloEmitidaAsync(evento, ct),
                    TiposEventoTesoreria.TarjetaRegaloAnulada => await ProcesarTarjetaRegaloAnuladaAsync(evento, ct),
                    _ => ResultadoEvento.TipoDesconocido($"Tipo de evento no soportado: '{evento.Tipo}'.")
                };

                if (resultado.Resultado != ResultadoIngesta.Aplicado)
                {
                    await transaction.RollbackAsync(ct);
                    return resultado;
                }

                _context.EventosProcesados.Add(new EventoProcesado
                {
                    EventoId = evento.EventoId,
                    Tipo = evento.Tipo,
                    Payload = evento.Payload.GetRawText(),
                    OcurridoEn = evento.OcurridoEn,
                    RecibidoEn = DateTime.Now
                });

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return resultado;
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync(ct);

                // Dos entregas simultáneas del mismo evento: el índice único del
                // EventoId decide y el perdedor responde duplicado sin romper.
                if (await _context.EventosProcesados.AsNoTracking()
                        .AnyAsync(e => e.EventoId == evento.EventoId, ct))
                {
                    return ResultadoEvento.Duplicado("El evento ya fue procesado.");
                }

                _logger.LogError(ex, "Error de base al procesar el evento {EventoId}", evento.EventoId);
                throw;
            }
            catch (EventoInvalidoException ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogWarning("Evento {EventoId} rechazado: {Motivo}", evento.EventoId, ex.Message);
                return ResultadoEvento.Invalido(ex.Message);
            }
            catch (AsientoInvalidoException ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogWarning("Asiento inválido en el evento {EventoId}: {Motivo}", evento.EventoId, ex.Message);
                return ResultadoEvento.Invalido(ex.Message);
            }
        }

        private async Task<ResultadoEvento> ProcesarPagoAprobadoAsync(EventoEntranteDto evento, CancellationToken ct)
        {
            var pago = Deserializar<PagoAprobadoEvento>(evento);

            // Un pedido tiene un solo cobro válido en la tienda: un segundo alta
            // (aun con otro EventoId) sería plata duplicada.
            if (await _context.PagosRegistrados.AsNoTracking()
                    .AnyAsync(p => p.PedidoId == pago.PedidoId, ct))
            {
                return ResultadoEvento.Duplicado($"El pedido #{pago.PedidoId} ya tiene un pago registrado.");
            }

            var cuentas = await ObtenerPlanAsync(ct);
            var asiento = ContabilizadorDeEventos.PagoAprobado(pago, cuentas);
            asiento.EventoId = evento.EventoId;

            _context.Asientos.Add(asiento);
            _context.PagosRegistrados.Add(new PagoRegistrado
            {
                EventoId = evento.EventoId,
                PedidoId = pago.PedidoId,
                MetodoPago = pago.MetodoPago,
                Monto = decimal.Round(pago.Monto, 2),
                Subtotal = decimal.Round(pago.Subtotal, 2),
                CostoEnvio = decimal.Round(pago.CostoEnvio, 2),
                MontoConTarjetaRegalo = decimal.Round(pago.MontoConTarjetaRegalo, 2),
                Fecha = pago.Fecha,
                TransaccionPagoId = pago.TransaccionPagoId,
                Estado = EstadoPagoRegistrado.Aprobado,
                Asiento = asiento
            });

            _logger.LogInformation(
                "Pago aprobado contabilizado: pedido #{PedidoId}, {Metodo}, {Monto}.",
                pago.PedidoId, pago.MetodoPago, pago.Monto);

            return ResultadoEvento.Aplicado();
        }

        private async Task<ResultadoEvento> ProcesarPagoReembolsadoAsync(EventoEntranteDto evento, CancellationToken ct)
        {
            var reembolso = Deserializar<PagoReembolsadoEvento>(evento);

            var pago = await _context.PagosRegistrados
                .FirstOrDefaultAsync(p => p.PedidoId == reembolso.PedidoId, ct);

            if (pago is null)
                return ResultadoEvento.Invalido($"No hay un pago registrado para el pedido #{reembolso.PedidoId}.");

            // La plata ya volvió: un segundo reembolso del mismo pedido no puede
            // generar otro asiento, aunque llegue con otro EventoId.
            if (pago.Estado == EstadoPagoRegistrado.Reembolsado)
                return ResultadoEvento.Duplicado($"El pago del pedido #{reembolso.PedidoId} ya fue reembolsado.");

            var cuentas = await ObtenerPlanAsync(ct);
            var asiento = ContabilizadorDeEventos.PagoReembolsado(reembolso, pago, cuentas);
            asiento.EventoId = evento.EventoId;

            _context.Asientos.Add(asiento);
            pago.Estado = EstadoPagoRegistrado.Reembolsado;
            pago.AsientoReembolso = asiento;

            _logger.LogInformation(
                "Reembolso contabilizado: pedido #{PedidoId}, {Metodo}, {Monto}.",
                reembolso.PedidoId, reembolso.MetodoPago, reembolso.Monto);

            return ResultadoEvento.Aplicado();
        }

        private async Task<ResultadoEvento> ProcesarTarjetaRegaloEmitidaAsync(EventoEntranteDto evento, CancellationToken ct)
        {
            var emision = Deserializar<TarjetaRegaloEmitidaEvento>(evento);

            var cuentas = await ObtenerPlanAsync(ct);
            var asiento = ContabilizadorDeEventos.TarjetaRegaloEmitida(emision, cuentas);
            asiento.EventoId = evento.EventoId;

            var compraId = emision.CompraTarjetaRegaloId;
            var tarjetaId = emision.TarjetaRegaloId;
            if (await _context.TarjetasRegaloContabilizadas.AsNoTracking()
                    .AnyAsync(t => t.Tipo == TipoTarjetaRegaloContabilizada.Emitida
                        && ((compraId != null && t.CompraTarjetaRegaloId == compraId)
                            || (tarjetaId != null && t.TarjetaRegaloId == tarjetaId)), ct))
            {
                return ResultadoEvento.Duplicado("La emisión de la tarjeta de regalo ya fue contabilizada.");
            }

            _context.Asientos.Add(asiento);
            _context.TarjetasRegaloContabilizadas.Add(new TarjetaRegaloContabilizada
            {
                EventoId = evento.EventoId,
                Tipo = TipoTarjetaRegaloContabilizada.Emitida,
                CompraTarjetaRegaloId = compraId,
                TarjetaRegaloId = tarjetaId,
                Monto = decimal.Round(emision.Monto, 2),
                Fecha = emision.Fecha,
                Asiento = asiento
            });

            _logger.LogInformation(
                "Emisión de tarjeta de regalo contabilizada: compra {CompraId}, tarjeta {TarjetaRegaloId}, {Monto} (cortesía: {Cortesia}).",
                compraId, tarjetaId, emision.Monto, emision.Cortesia);

            return ResultadoEvento.Aplicado();
        }

        private async Task<ResultadoEvento> ProcesarTarjetaRegaloAnuladaAsync(EventoEntranteDto evento, CancellationToken ct)
        {
            var anulacion = Deserializar<TarjetaRegaloAnuladaEvento>(evento);

            var cuentas = await ObtenerPlanAsync(ct);
            var asiento = ContabilizadorDeEventos.TarjetaRegaloAnulada(anulacion, cuentas);
            asiento.EventoId = evento.EventoId;

            if (await _context.TarjetasRegaloContabilizadas.AsNoTracking()
                    .AnyAsync(t => t.Tipo == TipoTarjetaRegaloContabilizada.Anulada
                        && t.TarjetaRegaloId == anulacion.TarjetaRegaloId, ct))
            {
                return ResultadoEvento.Duplicado(
                    $"La anulación de la tarjeta de regalo #{anulacion.TarjetaRegaloId} ya fue contabilizada.");
            }

            _context.Asientos.Add(asiento);
            _context.TarjetasRegaloContabilizadas.Add(new TarjetaRegaloContabilizada
            {
                EventoId = evento.EventoId,
                Tipo = TipoTarjetaRegaloContabilizada.Anulada,
                TarjetaRegaloId = anulacion.TarjetaRegaloId,
                Monto = decimal.Round(anulacion.Monto, 2),
                Fecha = anulacion.Fecha,
                Asiento = asiento
            });

            _logger.LogInformation(
                "Anulación de tarjeta de regalo contabilizada: tarjeta {TarjetaRegaloId}, {Monto}.",
                anulacion.TarjetaRegaloId, anulacion.Monto);

            return ResultadoEvento.Aplicado();
        }

        private static T Deserializar<T>(EventoEntranteDto evento)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(evento.Payload.GetRawText(), Json)
                    ?? throw new EventoInvalidoException("El payload está vacío.");
            }
            catch (JsonException)
            {
                throw new EventoInvalidoException("El payload no tiene el formato esperado.");
            }
        }

        private async Task<Dictionary<string, int>> ObtenerPlanAsync(CancellationToken ct)
        {
            var cuentas = await _context.Cuentas.AsNoTracking()
                .Select(c => new { c.Codigo, c.CuentaId })
                .ToListAsync(ct);

            return cuentas.ToDictionary(c => c.Codigo, c => c.CuentaId, StringComparer.Ordinal);
        }
    }
}
