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
    public class CompraTarjetaRegaloService : ICompraTarjetaRegaloService
    {
        private readonly TiendaContext _context;
        private readonly IAppSettingsService _appSettings;
        private readonly IImagenService _imagenService;
        private readonly ILogger<CompraTarjetaRegaloService> _logger;

        public CompraTarjetaRegaloService(
            TiendaContext context,
            IAppSettingsService appSettings,
            IImagenService imagenService,
            ILogger<CompraTarjetaRegaloService> logger)
        {
            _context = context;
            _appSettings = appSettings;
            _imagenService = imagenService;
            _logger = logger;
        }

        public async Task<CompraTarjetaRegaloPagoDto> CrearCompraAsync(
            CrearCompraTarjetaRegaloDto dto,
            int usuarioId,
            CancellationToken ct = default)
        {
            ValidarCompra(dto);

            var monto = await _context.MontosTarjetaRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.MontoTarjetaRegaloId == dto.MontoTarjetaRegaloId && m.Activo, ct)
                ?? throw new TarjetaRegaloNoValidaException("La denominación elegida no está disponible.");

            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId, ct)
                ?? throw new TarjetaRegaloNoValidaException("El usuario no existe.");

            var compra = new CompraTarjetaRegalo
            {
                UsuarioId = usuarioId,
                MontoUnitario = monto.Monto,
                Cantidad = dto.Cantidad,
                Total = monto.Monto * dto.Cantidad,
                MetodoPago = dto.MetodoPago,
                Estado = EstadoCompraTarjetaRegalo.Pendiente,
                DestinatarioNombre = dto.DestinatarioNombre.Trim(),
                DestinatarioEmail = dto.DestinatarioEmail.Trim(),
                Mensaje = string.IsNullOrWhiteSpace(dto.Mensaje) ? null : dto.Mensaje.Trim(),
                FechaCompra = DateTime.Now
            };

            _context.ComprasTarjetaRegalo.Add(compra);
            await _context.SaveChangesAsync(ct);

            return new CompraTarjetaRegaloPagoDto(
                compra.CompraTarjetaRegaloId,
                usuario.Email,
                usuario.Nombre,
                compra.MontoUnitario,
                compra.Cantidad,
                compra.Total,
                $"Tarjetas de regalo x{compra.Cantidad}");
        }

        public async Task<CompraTarjetaRegaloPagoDto?> ObtenerParaPagoAsync(int compraId, int usuarioId, CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .Include(c => c.Usuario)
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId && c.UsuarioId == usuarioId, ct);

            if (compra is null || compra.Estado != EstadoCompraTarjetaRegalo.Pendiente || compra.EstaVencida())
                return null;

            return new CompraTarjetaRegaloPagoDto(
                compra.CompraTarjetaRegaloId,
                compra.Usuario.Email,
                compra.Usuario.Nombre,
                compra.MontoUnitario,
                compra.Cantidad,
                compra.Total,
                $"Tarjetas de regalo x{compra.Cantidad}");
        }

        public async Task<bool> ConfirmarPagoAsync(
            int compraId,
            decimal montoPagado,
            string? transaccionPagoId,
            CancellationToken ct = default)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                var compra = await _context.ComprasTarjetaRegalo
                    .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId, ct);

                if (compra is null)
                    return false;

                // Idempotencia: un retry del webhook no emite dos veces.
                if (compra.Estado == EstadoCompraTarjetaRegalo.Pagada)
                    return true;

                if (compra.Estado != EstadoCompraTarjetaRegalo.Pendiente)
                    return false;

                if (compra.EstaVencida())
                {
                    compra.Estado = EstadoCompraTarjetaRegalo.Vencida;
                    await _context.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return false;
                }

                if (decimal.Round(montoPagado, 2) != decimal.Round(compra.Total, 2))
                {
                    _logger.LogWarning(
                        "El pago de la compra de gift card {CompraId} no coincide: esperado {Esperado}, recibido {Recibido}.",
                        compraId, compra.Total, montoPagado);
                    return false;
                }

                var vencimiento = CalcularVencimiento();
                var codigos = new List<string>(compra.Cantidad);

                for (var i = 0; i < compra.Cantidad; i++)
                {
                    var codigo = await GenerarCodigoUnicoAsync(codigos, ct);
                    codigos.Add(codigo);

                    var tarjeta = new TarjetaRegalo
                    {
                        Codigo = codigo,
                        MontoInicial = compra.MontoUnitario,
                        Saldo = compra.MontoUnitario,
                        Estado = EstadoTarjetaRegalo.Activa,
                        FechaEmision = DateTime.Now,
                        FechaVencimiento = vencimiento,
                        Origen = OrigenTarjetaRegalo.Compra,
                        CompradorUsuarioId = compra.UsuarioId,
                        CompraTarjetaRegaloId = compra.CompraTarjetaRegaloId,
                        DestinatarioNombre = compra.DestinatarioNombre,
                        DestinatarioEmail = compra.DestinatarioEmail,
                        Mensaje = compra.Mensaje
                    };

                    _context.TarjetasRegalo.Add(tarjeta);
                    _context.MovimientosTarjetaRegalo.Add(new MovimientoTarjetaRegalo
                    {
                        TarjetaRegalo = tarjeta,
                        Tipo = TipoMovimientoTarjetaRegalo.Emision,
                        Monto = compra.MontoUnitario,
                        SaldoResultante = compra.MontoUnitario,
                        Fecha = DateTime.Now,
                        Detalle = $"Compra #{compra.CompraTarjetaRegaloId}"
                    });
                }

                compra.Estado = EstadoCompraTarjetaRegalo.Pagada;
                compra.FechaPago = DateTime.Now;
                compra.TransaccionPagoId = transaccionPagoId;

                OutboxDeEventos.EncolarTarjetaRegaloEmitida(
                    _context,
                    compra.CompraTarjetaRegaloId,
                    null,
                    compra.Total,
                    compra.MetodoPago.ToString(),
                    cortesia: false);

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                // Después del commit: si el email falla, la emisión ya es válida y
                // Hangfire reintenta el aviso.
                BackgroundJob.Enqueue<IEmailService>(x => x.EnviarTarjetaRegaloAsync(
                    compra.DestinatarioEmail,
                    compra.DestinatarioNombre,
                    codigos.ToArray(),
                    compra.MontoUnitario,
                    vencimiento,
                    compra.Mensaje));

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al confirmar el pago de la compra de gift card {CompraId}.", compraId);
                await TransaccionSegura.RevertirAsync(transaction, _logger, ct);
                throw;
            }
        }

        public async Task AdjuntarComprobanteAsync(int compraId, int usuarioId, string url, CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId && c.UsuarioId == usuarioId, ct)
                ?? throw new TarjetaRegaloNoValidaException("La compra no existe.");

            if (compra.Estado != EstadoCompraTarjetaRegalo.Pendiente || compra.MetodoPago != MetodoPago.Transferencia)
                throw new TarjetaRegaloNoValidaException("La compra no admite comprobante.");

            compra.ComprobanteUrl = url;
            compra.FechaComprobante = DateTime.Now;
            await _context.SaveChangesAsync(ct);
        }

        public async Task<bool> AprobarTransferenciaAsync(int compraId, CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId, ct)
                ?? throw new TarjetaRegaloNoValidaException("La compra no existe.");

            if (compra.MetodoPago != MetodoPago.Transferencia)
                throw new TarjetaRegaloNoValidaException("La compra no es por transferencia.");
            if (compra.Estado != EstadoCompraTarjetaRegalo.Pendiente)
                throw new TarjetaRegaloNoValidaException("La compra ya no está pendiente.");
            if (string.IsNullOrWhiteSpace(compra.ComprobanteUrl))
                throw new TarjetaRegaloNoValidaException("La compra no tiene comprobante para aprobar.");

            return await ConfirmarPagoAsync(compraId, compra.Total, null, ct);
        }

        public async Task RechazarTransferenciaAsync(int compraId, string motivo, CancellationToken ct = default)
        {
            var compra = await _context.ComprasTarjetaRegalo
                .FirstOrDefaultAsync(c => c.CompraTarjetaRegaloId == compraId, ct)
                ?? throw new TarjetaRegaloNoValidaException("La compra no existe.");

            if (compra.Estado != EstadoCompraTarjetaRegalo.Pendiente || compra.MetodoPago != MetodoPago.Transferencia)
                throw new TarjetaRegaloNoValidaException("La compra no se puede rechazar.");

            compra.Estado = EstadoCompraTarjetaRegalo.Rechazada;
            await _context.SaveChangesAsync(ct);

            // La baja del comprobante en Cloudinary es un efecto externo: va
            // después del commit y best-effort (un fallo no deshace el rechazo).
            if (!string.IsNullOrEmpty(compra.ComprobanteUrl))
            {
                try
                {
                    var publicId = _imagenService.ExtraerPublicIdDesdeUrl(compra.ComprobanteUrl);
                    if (!string.IsNullOrEmpty(publicId))
                        await _imagenService.BorrarImagenAsync(publicId, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "No se pudo borrar el comprobante de Cloudinary de la compra de gift card {CompraId}", compraId);
                }
            }

            _logger.LogInformation("Compra de gift card {CompraId} rechazada: {Motivo}", compraId, motivo);
        }

        public async Task<int> CancelarVencidasAsync(CancellationToken ct = default)
        {
            var limite = DateTime.Now.Subtract(CompraTarjetaRegalo.TiempoMaximoPagoPendiente);

            var ids = await _context.ComprasTarjetaRegalo
                .AsNoTracking()
                .Where(c => c.Estado == EstadoCompraTarjetaRegalo.Pendiente && c.FechaCompra <= limite)
                .Select(c => c.CompraTarjetaRegaloId)
                .ToListAsync(ct);

            var canceladas = 0;
            foreach (var id in ids)
            {
                var filas = await _context.ComprasTarjetaRegalo
                    .Where(c => c.CompraTarjetaRegaloId == id
                        && c.Estado == EstadoCompraTarjetaRegalo.Pendiente
                        && c.FechaCompra <= limite)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.Estado, EstadoCompraTarjetaRegalo.Vencida), ct);

                canceladas += filas;
            }

            return canceladas;
        }

        private async Task<string> GenerarCodigoUnicoAsync(ICollection<string> generadosEnLaCompra, CancellationToken ct)
        {
            for (var intento = 0; intento < 5; intento++)
            {
                var codigo = CodigoTarjetaRegalo.Generar();
                if (generadosEnLaCompra.Contains(codigo))
                    continue;
                if (!await _context.TarjetasRegalo.AnyAsync(t => t.Codigo == codigo, ct))
                    return codigo;
            }

            throw new InvalidOperationException("No se pudo generar un código de tarjeta único.");
        }

        private DateTime? CalcularVencimiento()
        {
            var valor = _appSettings.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, "365");
            if (!int.TryParse(valor, out var dias) || dias <= 0)
                return null;

            return DateTime.Now.Date.AddDays(dias);
        }

        private static void ValidarCompra(CrearCompraTarjetaRegaloDto dto)
        {
            if (dto.Cantidad < 1 || dto.Cantidad > CompraTarjetaRegalo.MaximoTarjetasPorCompra)
                throw new TarjetaRegaloNoValidaException($"La cantidad debe estar entre 1 y {CompraTarjetaRegalo.MaximoTarjetasPorCompra}.");
            if (dto.MetodoPago is not (MetodoPago.MercadoPago or MetodoPago.Transferencia))
                throw new TarjetaRegaloNoValidaException("La compra online solo admite Mercado Pago o transferencia.");
            if (string.IsNullOrWhiteSpace(dto.DestinatarioNombre))
                throw new TarjetaRegaloNoValidaException("El nombre del destinatario es obligatorio.");
            if (string.IsNullOrWhiteSpace(dto.DestinatarioEmail) || !dto.DestinatarioEmail.Contains('@'))
                throw new TarjetaRegaloNoValidaException("El email del destinatario no es válido.");
        }
    }
}
