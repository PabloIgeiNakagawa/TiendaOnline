using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Outbox;

namespace TiendaOnline.Infrastructure.Services.TarjetasRegalo
{
    public class TarjetaRegaloCommandService : ITarjetaRegaloCommandService
    {
        private readonly TiendaContext _context;
        private readonly IAppSettingsService _appSettings;
        private readonly ILogger<TarjetaRegaloCommandService> _logger;

        public TarjetaRegaloCommandService(
            TiendaContext context,
            IAppSettingsService appSettings,
            ILogger<TarjetaRegaloCommandService> logger)
        {
            _context = context;
            _appSettings = appSettings;
            _logger = logger;
        }

        public async Task<TarjetaRegaloDto> EmitirManualAsync(EmisionManualTarjetaRegaloDto dto, CancellationToken ct = default)
        {
            ValidarEmision(dto);

            var vencimiento = CalcularVencimiento(dto.FechaVencimiento);
            if (vencimiento.HasValue && vencimiento.Value <= DateTime.Now)
                throw new TarjetaRegaloNoValidaException("La fecha de vencimiento debe ser futura.");

            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                var tarjeta = new TarjetaRegalo
                {
                    Codigo = await GenerarCodigoUnicoAsync(ct),
                    MontoInicial = dto.Monto,
                    Saldo = dto.Monto,
                    Estado = EstadoTarjetaRegalo.Activa,
                    FechaEmision = DateTime.Now,
                    FechaVencimiento = vencimiento,
                    Origen = OrigenTarjetaRegalo.Manual,
                    DestinatarioNombre = dto.DestinatarioNombre.Trim(),
                    DestinatarioEmail = dto.DestinatarioEmail.Trim(),
                    Mensaje = string.IsNullOrWhiteSpace(dto.Mensaje) ? null : dto.Mensaje.Trim()
                };

                _context.TarjetasRegalo.Add(tarjeta);
                _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
                {
                    TarjetaRegalo = tarjeta,
                    Tipo = TipoMovimientoTarjetaRegalo.Emision,
                    Monto = dto.Monto,
                    SaldoResultante = dto.Monto,
                    Fecha = DateTime.Now,
                    Detalle = "Emisión manual"
                });

                // Primero se persiste la tarjeta para que el evento contable lleve
                // su id real (idempotencia económica en Tesorería); todo sigue en
                // la misma transacción: se confirma junto o no existe.
                await _context.SaveChangesAsync(ct);

                OutboxDeEventos.EncolarTarjetaRegaloEmitida(
                    _context, null, tarjeta.TarjetaRegaloId, dto.Monto, EventosTesoreria.MetodoCortesia, cortesia: true);

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                var emitida = Mapear(tarjeta);
                TarjetaRegaloEmails.Encolar(emitida, new[] { emitida.Codigo });
                return emitida;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al emitir una tarjeta de regalo manual.");
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public async Task AnularAsync(int tarjetaRegaloId, CancellationToken ct = default)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                var tarjeta = await _context.TarjetasRegalo.FirstOrDefaultAsync(t => t.TarjetaRegaloId == tarjetaRegaloId, ct)
                    ?? throw new TarjetaRegaloNoValidaException("La tarjeta no existe.");

                if (tarjeta.Estado == EstadoTarjetaRegalo.Anulada)
                    return;

                if (tarjeta.Saldo > 0 && tarjeta.Saldo < tarjeta.MontoInicial)
                    throw new TarjetaRegaloNoValidaException(
                        "La tarjeta tiene saldo parcial: no se puede anular sin perder el saldo del cliente.");

                if (tarjeta.Saldo > 0)
                {
                    _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
                    {
                        TarjetaRegaloId = tarjeta.TarjetaRegaloId,
                        Tipo = TipoMovimientoTarjetaRegalo.Anulacion,
                        Monto = tarjeta.Saldo,
                        SaldoResultante = 0,
                        Fecha = DateTime.Now,
                        Detalle = "Anulación con saldo completo"
                    });

                    OutboxDeEventos.EncolarTarjetaRegaloAnulada(_context, tarjeta.TarjetaRegaloId, tarjeta.Saldo);
                }

                tarjeta.Saldo = 0;
                tarjeta.Estado = EstadoTarjetaRegalo.Anulada;
                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al anular la tarjeta de regalo {TarjetaRegaloId}.", tarjetaRegaloId);
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public async Task<int> MarcarVencidasAsync(CancellationToken ct = default)
        {
            var ahora = DateTime.Now;
            var filas = await _context.TarjetasRegalo
                .Where(t => t.Estado == EstadoTarjetaRegalo.Activa
                    && t.Saldo > 0
                    && t.FechaVencimiento != null
                    && t.FechaVencimiento < ahora)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Estado, EstadoTarjetaRegalo.Vencida), ct);

            if (filas > 0)
                _logger.LogInformation("Se marcaron {Cantidad} tarjetas de regalo como vencidas.", filas);

            return filas;
        }

        public async Task AplicarCanjeAsync(int tarjetaRegaloId, int pedidoId, decimal monto, CancellationToken ct = default)
        {
            if (monto <= 0)
                throw new TarjetaRegaloNoValidaException("El monto del canje debe ser mayor a cero.");

            var ahora = DateTime.Now;
            var transaccionPropia = _context.Database.CurrentTransaction is null;
            await using var transaction = transaccionPropia
                ? await _context.Database.BeginTransactionAsync(ct)
                : null;

            try
            {
                // Claim condicional: el check y el débito son la misma instrucción.
                // El estado pasa a Agotada cuando el saldo previo era exactamente el monto.
                var filas = await _context.TarjetasRegalo
                    .Where(t => t.TarjetaRegaloId == tarjetaRegaloId
                        && t.Estado == EstadoTarjetaRegalo.Activa
                        && t.Saldo >= monto
                        && (t.FechaVencimiento == null || t.FechaVencimiento >= ahora))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.Saldo, t => t.Saldo - monto)
                        .SetProperty(t => t.Estado, t => t.Saldo == monto ? EstadoTarjetaRegalo.Agotada : t.Estado), ct);

                if (filas == 0)
                    throw new TarjetaRegaloNoDisponibleException("La tarjeta no está disponible para el canje.");

                var saldoResultante = await _context.TarjetasRegalo
                    .AsNoTracking()
                    .Where(t => t.TarjetaRegaloId == tarjetaRegaloId)
                    .Select(t => t.Saldo)
                    .FirstAsync(ct);

                _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
                {
                    TarjetaRegaloId = tarjetaRegaloId,
                    Tipo = TipoMovimientoTarjetaRegalo.Canje,
                    Monto = monto,
                    SaldoResultante = saldoResultante,
                    PedidoId = pedidoId,
                    Fecha = DateTime.Now,
                    Detalle = $"Canje en pedido #{pedidoId}"
                });

                await _context.SaveChangesAsync(ct);

                if (transaction != null)
                    await transaction.CommitAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al aplicar el canje de la tarjeta {TarjetaRegaloId} en el pedido {PedidoId}.", tarjetaRegaloId, pedidoId);
                if (transaction != null)
                    await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public async Task<TarjetaRegaloDto?> RevertirCanjeAsync(int tarjetaRegaloId, int pedidoId, decimal monto, CancellationToken ct = default)
        {
            if (monto <= 0)
                return null;

            var tarjeta = await _context.TarjetasRegalo.FirstOrDefaultAsync(t => t.TarjetaRegaloId == tarjetaRegaloId, ct);
            if (tarjeta is null)
            {
                _logger.LogWarning("No se pudo revertir el canje: la tarjeta {TarjetaRegaloId} no existe.", tarjetaRegaloId);
                return null;
            }

            if (tarjeta.Estado == EstadoTarjetaRegalo.Anulada)
            {
                // La tarjeta se anuló mientras el pedido estaba en curso: el saldo
                // vuelve en una tarjeta nueva con el mismo destinatario.
                var nueva = new TarjetaRegalo
                {
                    Codigo = await GenerarCodigoUnicoAsync(ct),
                    MontoInicial = monto,
                    Saldo = monto,
                    Estado = EstadoTarjetaRegalo.Activa,
                    FechaEmision = DateTime.Now,
                    FechaVencimiento = tarjeta.FechaVencimiento,
                    Origen = tarjeta.Origen,
                    CompraTarjetaRegaloId = tarjeta.CompraTarjetaRegaloId,
                    CompradorUsuarioId = tarjeta.CompradorUsuarioId,
                    DestinatarioNombre = tarjeta.DestinatarioNombre,
                    DestinatarioEmail = tarjeta.DestinatarioEmail,
                    Mensaje = tarjeta.Mensaje
                };

                _context.TarjetasRegalo.Add(nueva);
                _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
                {
                    TarjetaRegalo = nueva,
                    Tipo = TipoMovimientoTarjetaRegalo.Emision,
                    Monto = monto,
                    SaldoResultante = monto,
                    PedidoId = pedidoId,
                    Fecha = DateTime.Now,
                    Detalle = $"Reversión de canje del pedido #{pedidoId}"
                });

                await _context.SaveChangesAsync(ct);
                return Mapear(nueva);
            }

            tarjeta.Saldo += monto;
            if (tarjeta.Estado == EstadoTarjetaRegalo.Agotada)
                tarjeta.Estado = EstadoTarjetaRegalo.Activa;

            _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
            {
                TarjetaRegaloId = tarjeta.TarjetaRegaloId,
                Tipo = TipoMovimientoTarjetaRegalo.Reversion,
                Monto = monto,
                SaldoResultante = tarjeta.Saldo,
                PedidoId = pedidoId,
                Fecha = DateTime.Now,
                Detalle = $"Reversión de canje del pedido #{pedidoId}"
            });

            await _context.SaveChangesAsync(ct);
            return null;
        }

        private async Task<string> GenerarCodigoUnicoAsync(CancellationToken ct)
        {
            for (var intento = 0; intento < 5; intento++)
            {
                var codigo = CodigoTarjetaRegalo.Generar();
                if (!await _context.TarjetasRegalo.AnyAsync(t => t.Codigo == codigo, ct))
                    return codigo;
            }

            throw new InvalidOperationException("No se pudo generar un código de tarjeta único.");
        }

        private DateTime? CalcularVencimiento(DateTime? solicitado)
        {
            if (solicitado.HasValue)
                return solicitado.Value;

            var valor = _appSettings.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, "365");
            if (!int.TryParse(valor, out var dias) || dias <= 0)
                return null;

            return DateTime.Now.Date.AddDays(dias);
        }

        private static void ValidarEmision(EmisionManualTarjetaRegaloDto dto)
        {
            if (dto.Monto <= 0)
                throw new TarjetaRegaloNoValidaException("El monto debe ser mayor a cero.");
            if (dto.Monto != decimal.Round(dto.Monto, 2))
                throw new TarjetaRegaloNoValidaException("El monto admite como máximo dos decimales.");
            if (string.IsNullOrWhiteSpace(dto.DestinatarioNombre))
                throw new TarjetaRegaloNoValidaException("El nombre del destinatario es obligatorio.");
            if (string.IsNullOrWhiteSpace(dto.DestinatarioEmail) || !dto.DestinatarioEmail.Contains('@'))
                throw new TarjetaRegaloNoValidaException("El email del destinatario no es válido.");
        }

        private static TarjetaRegaloDto Mapear(TarjetaRegalo t) => new(
            t.TarjetaRegaloId,
            t.Codigo,
            CodigoTarjetaRegalo.Enmascarar(t.Codigo),
            t.MontoInicial,
            t.Saldo,
            t.Estado,
            t.Origen,
            t.FechaEmision,
            t.FechaVencimiento,
            t.DestinatarioNombre,
            t.DestinatarioEmail,
            t.Mensaje,
            t.CompraTarjetaRegaloId,
            t.CompradorUsuarioId);
    }
}
