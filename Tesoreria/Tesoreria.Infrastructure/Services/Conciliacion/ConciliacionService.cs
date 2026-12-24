using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesoreria.Application.Conciliacion;
using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;
using Tesoreria.Infrastructure.Persistence;

namespace Tesoreria.Infrastructure.Services.Conciliacion
{
    /// <summary>
    /// Conciliación entre la plata que informan las fuentes externas y la que
    /// registró el ledger. Importar no concilia: el lote se revisa primero y el
    /// matching corre como paso explícito. La conciliación es evidencia, nunca
    /// mueve el libro; una diferencia solo sugiere la cuenta del ajuste que
    /// después aprueba el flujo maker-checker.
    /// </summary>
    public class ConciliacionService : IConciliacionService
    {
        private const int DiasVentanaMatch = 10;
        private const int MaximoMovimientosResumen = 100;
        private const int MaximoImportacionesResumen = 20;

        private const string MetodoMercadoPago = "MercadoPago";
        private const string MetodoTransferencia = "Transferencia";

        private readonly TesoreriaContext _context;
        private readonly ICsvDeMovimientos _csv;
        private readonly ILogger<ConciliacionService> _logger;

        public ConciliacionService(
            TesoreriaContext context,
            ICsvDeMovimientos csv,
            ILogger<ConciliacionService> logger)
        {
            _context = context;
            _csv = csv;
            _logger = logger;
        }

        public async Task<ResultadoImportacionDto> ImportarCsvAsync(
            ImportarCsvRequest request,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(request.NombreArchivo))
            {
                return ResultadoImportacionDto.Invalido(
                    new[] { new ErrorCsv(0, "El archivo no tiene nombre.") }, 0);
            }

            if (request.NombreArchivo.Length > 200)
            {
                return ResultadoImportacionDto.Invalido(
                    new[] { new ErrorCsv(0, "El nombre del archivo supera los 200 caracteres.") }, 0);
            }

            var parseo = _csv.Parsear(request.Contenido, request.Formato);
            if (!parseo.EsValido)
                return ResultadoImportacionDto.Invalido(parseo.Errores, parseo.FilasLeidas);

            var hash = HashSha256(request.Contenido);
            var origen = request.Formato == FormatoCsv.MercadoPago
                ? OrigenMovimientoExterno.LiquidacionMercadoPago
                : OrigenMovimientoExterno.ExtractoBancario;

            // Dos importaciones simultáneas de archivos distintos pueden pasar
            // el chequeo de referencias y chocar contra el índice único. El
            // perdedor reintenta: en la segunda vuelta ve las filas del ganador
            // y las cuenta como duplicadas en lugar de duplicar el movimiento.
            const int maximoIntentos = 3;

            for (var intento = 1; intento <= maximoIntentos; intento++)
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(ct);

                try
                {
                    var existente = await _context.ImportacionesConciliacion.AsNoTracking()
                        .FirstOrDefaultAsync(i => i.HashArchivo == hash, ct);

                    if (existente is not null)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        return ResultadoImportacionDto.Duplicada(
                            existente.ImportacionConciliacionId, existente.FilasLeidas);
                    }

                    // La deduplicación es por (origen, referencia): un mismo comprobante
                    // puede volver a aparecer en otro extracto sin duplicar plata. Las
                    // filas sin referencia no tienen identidad y se importan igual.
                    var referenciasExistentes = (await _context.MovimientosExternos.AsNoTracking()
                            .Where(m => m.Origen == origen && m.ReferenciaExterna != null)
                            .Select(m => m.ReferenciaExterna!)
                            .ToListAsync(ct))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var vistas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var nuevos = new List<MovimientoExterno>();
                    var duplicadas = 0;

                    foreach (var fila in parseo.Movimientos)
                    {
                        var referencia = string.IsNullOrWhiteSpace(fila.Referencia)
                            ? null
                            : fila.Referencia.Trim();

                        if (referencia is not null
                            && (!vistas.Add(referencia) || referenciasExistentes.Contains(referencia)))
                        {
                            duplicadas++;
                            continue;
                        }

                        nuevos.Add(new MovimientoExterno
                        {
                            Origen = origen,
                            Fecha = fila.Fecha,
                            Monto = fila.Monto,
                            ReferenciaExterna = referencia,
                            Descripcion = fila.Descripcion,
                            Estado = EstadoMovimientoExterno.Pendiente
                        });
                    }

                    var importacion = new ImportacionConciliacion
                    {
                        HashArchivo = hash,
                        Formato = request.Formato == FormatoCsv.MercadoPago
                            ? FormatoImportacion.LiquidacionMercadoPago
                            : FormatoImportacion.ExtractoBancario,
                        NombreArchivo = request.NombreArchivo.Trim(),
                        ImportadoEn = DateTime.Now,
                        FilasLeidas = parseo.FilasLeidas,
                        FilasImportadas = nuevos.Count,
                        FilasDuplicadas = duplicadas
                    };

                    foreach (var movimiento in nuevos)
                        importacion.Movimientos.Add(movimiento);

                    _context.ImportacionesConciliacion.Add(importacion);
                    await _context.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    _logger.LogInformation(
                        "Conciliación: importado '{Archivo}' ({Formato}) con {Importadas} movimientos y {Duplicadas} duplicados.",
                        importacion.NombreArchivo, importacion.Formato, importacion.FilasImportadas, importacion.FilasDuplicadas);

                    return new ResultadoImportacionDto(
                        true,
                        false,
                        importacion.ImportacionConciliacionId,
                        importacion.FilasLeidas,
                        importacion.FilasImportadas,
                        importacion.FilasDuplicadas,
                        Array.Empty<ErrorCsv>());
                }
                catch (DbUpdateException ex)
                {
                    await transaction.RollbackAsync(CancellationToken.None);

                    // El change tracker conserva el grafo que falló; el próximo
                    // intento arma uno nuevo con las referencias actualizadas.
                    _context.ChangeTracker.Clear();

                    // Dos subidas simultáneas del mismo archivo: el índice único del
                    // hash decide y el perdedor responde duplicado sin duplicar filas.
                    var ganadora = await _context.ImportacionesConciliacion.AsNoTracking()
                        .FirstOrDefaultAsync(i => i.HashArchivo == hash, ct);

                    if (ganadora is not null)
                    {
                        return ResultadoImportacionDto.Duplicada(
                            ganadora.ImportacionConciliacionId, ganadora.FilasLeidas);
                    }

                    if (intento < maximoIntentos)
                    {
                        _logger.LogWarning(
                            ex,
                            "Colisión de unicidad al importar '{Archivo}' (intento {Intento}/{Maximo}): se reintenta con las referencias actualizadas.",
                            request.NombreArchivo, intento, maximoIntentos);
                        continue;
                    }

                    _logger.LogError(ex, "Error de base al importar el archivo de conciliación '{Archivo}'", request.NombreArchivo);
                    throw;
                }
            }

            // Inalcanzable: el último intento retorna o lanza.
            throw new InvalidOperationException("La importación de conciliación terminó sin resultado.");
        }

        public async Task<ResultadoConciliacionDto> ConciliarPendientesAsync(CancellationToken ct = default)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);

            var movimientos = await _context.MovimientosExternos
                .Where(m => m.Origen != OrigenMovimientoExterno.ArqueoCaja
                    && (m.Estado == EstadoMovimientoExterno.Pendiente
                        || m.Estado == EstadoMovimientoExterno.Ambiguo))
                .OrderBy(m => m.MovimientoExternoId)
                .ToListAsync(ct);

            // Un pago conciliado no se reutiliza: el índice único lo impide en la
            // base, pero además se excluye de los candidatos para no marcarlo ambiguo.
            var usados = (await _context.MovimientosExternos.AsNoTracking()
                    .Where(m => m.PagoRegistradoId != null)
                    .Select(m => m.PagoRegistradoId!.Value)
                    .ToListAsync(ct))
                .ToHashSet();

            var pagos = await _context.PagosRegistrados.AsNoTracking()
                .Where(p => p.Estado == EstadoPagoRegistrado.Aprobado)
                .OrderBy(p => p.Fecha)
                .ToListAsync(ct);

            int conciliados = 0, conDiferencia = 0, ambiguos = 0, sinMatch = 0;

            foreach (var movimiento in movimientos)
            {
                var metodo = movimiento.Origen == OrigenMovimientoExterno.LiquidacionMercadoPago
                    ? MetodoMercadoPago
                    : MetodoTransferencia;

                var disponibles = pagos
                    .Where(p => !usados.Contains(p.PagoRegistradoId)
                        && string.Equals(p.MetodoPago, metodo, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var candidatos = BuscarCandidatos(movimiento, disponibles);

                if (candidatos.Count == 1)
                {
                    var pago = candidatos[0];
                    usados.Add(pago.PagoRegistradoId);

                    // La parte de un pedido cubierta con tarjeta de regalo no
                    // liquida por la fuente externa: se concilia el neto cobrado.
                    var montoEsperado = MontoACobrar(pago);

                    // El externo menos el ledger: negativo = entró menos de lo esperado.
                    var diferencia = decimal.Round(movimiento.Monto - montoEsperado, 2);

                    movimiento.PagoRegistradoId = pago.PagoRegistradoId;
                    movimiento.MontoEsperado = montoEsperado;
                    movimiento.Diferencia = diferencia;

                    if (diferencia == 0)
                    {
                        movimiento.Estado = EstadoMovimientoExterno.Conciliado;
                        movimiento.CuentaSugerida = null;
                        conciliados++;
                    }
                    else
                    {
                        movimiento.Estado = EstadoMovimientoExterno.ConDiferencia;
                        movimiento.CuentaSugerida =
                            movimiento.Origen == OrigenMovimientoExterno.LiquidacionMercadoPago && diferencia < 0
                                ? CodigosCuenta.ComisionesMercadoPago
                                : CodigosCuenta.DiferenciasDeConciliacion;
                        conDiferencia++;
                    }
                }
                else if (candidatos.Count > 1)
                {
                    LimpiarMatch(movimiento);
                    movimiento.Estado = EstadoMovimientoExterno.Ambiguo;
                    ambiguos++;

                    _logger.LogWarning(
                        "Conciliación ambigua: movimiento {MovimientoId} con {Candidatos} pagos candidatos.",
                        movimiento.MovimientoExternoId, candidatos.Count);
                }
                else
                {
                    LimpiarMatch(movimiento);
                    movimiento.Estado = EstadoMovimientoExterno.Pendiente;
                    sinMatch++;
                }
            }

            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return new ResultadoConciliacionDto(conciliados, conDiferencia, ambiguos, sinMatch);
        }

        public async Task<ResultadoArqueoDto> RegistrarArqueoAsync(
            RegistrarArqueoRequest request,
            CancellationToken ct = default)
        {
            if (request.Fecha == default)
                throw new ConciliacionInvalidaException("El arqueo necesita una fecha.");

            if (request.MontoContado < 0)
                throw new ConciliacionInvalidaException("El monto contado no puede ser negativo.");

            var observacion = string.IsNullOrWhiteSpace(request.Observacion)
                ? null
                : request.Observacion.Trim();

            if (observacion?.Length > 200)
                throw new ConciliacionInvalidaException("La observación no puede superar los 200 caracteres.");

            var cuentaCaja = await _context.Cuentas.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Codigo == CodigosCuenta.Caja, ct)
                ?? throw new ConciliacionInvalidaException("El plan de cuentas no tiene la cuenta de Caja (1.1).");

            var fecha = request.Fecha.Date;
            var hastaExclusivo = fecha.AddDays(1);

            // Saldo de Caja al cierre del día del arqueo: todo lo asentado antes
            // del día siguiente. Las sumas se hacen en memoria tras el fetch.
            var lineas = await _context.LineasAsiento.AsNoTracking()
                .Where(l => l.CuentaId == cuentaCaja.CuentaId && l.Asiento.Fecha < hastaExclusivo)
                .Select(l => new { l.Debe, l.Haber })
                .ToListAsync(ct);

            var saldoEsperado = decimal.Round(lineas.Sum(l => l.Debe) - lineas.Sum(l => l.Haber), 2);
            var contado = decimal.Round(request.MontoContado, 2);
            var diferencia = decimal.Round(contado - saldoEsperado, 2);

            var movimiento = new MovimientoExterno
            {
                Origen = OrigenMovimientoExterno.ArqueoCaja,
                Fecha = fecha,
                Monto = contado,
                Descripcion = observacion,
                Estado = diferencia == 0
                    ? EstadoMovimientoExterno.Conciliado
                    : EstadoMovimientoExterno.ConDiferencia,
                MontoEsperado = saldoEsperado,
                Diferencia = diferencia,
                CuentaSugerida = diferencia == 0 ? null : CodigosCuenta.DiferenciasDeConciliacion
            };

            _context.MovimientosExternos.Add(movimiento);
            await _context.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Arqueo de caja del {Fecha}: contado {Contado}, esperado {Esperado}, diferencia {Diferencia}.",
                fecha, contado, saldoEsperado, diferencia);

            return new ResultadoArqueoDto(
                movimiento.MovimientoExternoId,
                saldoEsperado,
                contado,
                diferencia,
                diferencia == 0,
                movimiento.CuentaSugerida);
        }

        public async Task<ResumenConciliacionDto> ObtenerResumenAsync(CancellationToken ct = default)
        {
            var movimientos = await _context.MovimientosExternos.AsNoTracking()
                .OrderByDescending(m => m.MovimientoExternoId)
                .Take(MaximoMovimientosResumen)
                .ToListAsync(ct);

            var importaciones = await _context.ImportacionesConciliacion.AsNoTracking()
                .OrderByDescending(i => i.ImportacionConciliacionId)
                .Take(MaximoImportacionesResumen)
                .ToListAsync(ct);

            // Totales de toda la tabla (no solo de los últimos mostrados): el
            // panel tiene que decir cuánto falta conciliar de verdad.
            var estados = await _context.MovimientosExternos.AsNoTracking()
                .Select(m => new { m.Estado, m.Diferencia })
                .ToListAsync(ct);

            return new ResumenConciliacionDto(
                movimientos.Select(AMovimientoDto).ToList(),
                importaciones.Select(i => new ImportacionResumenDto(
                    i.ImportacionConciliacionId,
                    i.Formato.ToString(),
                    i.NombreArchivo,
                    i.ImportadoEn,
                    i.FilasLeidas,
                    i.FilasImportadas,
                    i.FilasDuplicadas)).ToList(),
                estados.Count(e => e.Estado == EstadoMovimientoExterno.Pendiente),
                estados.Count(e => e.Estado == EstadoMovimientoExterno.Conciliado),
                estados.Count(e => e.Estado == EstadoMovimientoExterno.ConDiferencia),
                estados.Count(e => e.Estado == EstadoMovimientoExterno.Ambiguo),
                estados
                    .Where(e => e.Estado == EstadoMovimientoExterno.ConDiferencia)
                    .Sum(e => e.Diferencia ?? 0));
        }

        private static List<PagoRegistrado> BuscarCandidatos(
            MovimientoExterno movimiento,
            List<PagoRegistrado> disponibles)
        {
            // Match fuerte: la referencia externa es la transacción del pago.
            if (!string.IsNullOrWhiteSpace(movimiento.ReferenciaExterna))
            {
                var porReferencia = disponibles
                    .Where(p => !string.IsNullOrWhiteSpace(p.TransaccionPagoId)
                        && string.Equals(p.TransaccionPagoId, movimiento.ReferenciaExterna, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (porReferencia.Count > 0)
                    return porReferencia;
            }

            // Match débil: mismo importe neto dentro de una ventana de días. Más
            // de un candidato es ambiguo: lo resuelve una persona, no el algoritmo.
            return disponibles
                .Where(p => MontoACobrar(p) == movimiento.Monto
                    && Math.Abs((p.Fecha.Date - movimiento.Fecha.Date).TotalDays) <= DiasVentanaMatch)
                .ToList();
        }

        /// <summary>
        /// Lo que la fuente externa debería liquidar por un pago: el total menos
        /// la parte cubierta con tarjeta de regalo (solo caja/pasarela ingresa).
        /// </summary>
        private static decimal MontoACobrar(PagoRegistrado pago)
            => decimal.Round(pago.Monto - pago.MontoConTarjetaRegalo, 2);

        private static void LimpiarMatch(MovimientoExterno movimiento)
        {
            movimiento.PagoRegistradoId = null;
            movimiento.MontoEsperado = null;
            movimiento.Diferencia = null;
            movimiento.CuentaSugerida = null;
        }

        private static MovimientoExternoDto AMovimientoDto(MovimientoExterno movimiento)
            => new(
                movimiento.MovimientoExternoId,
                movimiento.Origen.ToString(),
                movimiento.Fecha,
                movimiento.Monto,
                movimiento.ReferenciaExterna,
                movimiento.Descripcion,
                movimiento.Estado.ToString(),
                movimiento.PagoRegistradoId,
                movimiento.MontoEsperado,
                movimiento.Diferencia,
                movimiento.CuentaSugerida);

        private static string HashSha256(string contenido)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contenido))).ToLowerInvariant();
    }
}
