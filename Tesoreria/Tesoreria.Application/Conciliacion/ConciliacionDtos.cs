namespace Tesoreria.Application.Conciliacion
{
    /// <summary>Formato de origen del CSV que sube el backoffice.</summary>
    public enum FormatoCsv
    {
        MercadoPago = 0,
        Banco = 1
    }

    public record MovimientoCsvDto(
        DateTime Fecha,
        string Referencia,
        decimal Monto,
        string? Descripcion);

    /// <summary>Error de una fila (o de la cabecera) con su número de línea.</summary>
    public record ErrorCsv(int Linea, string Detalle);

    /// <summary>
    /// Resultado del parseo puro de un CSV. Un lote con errores no se importa:
    /// es preferible no conciliar que conciliar plata mal leída.
    /// </summary>
    public record ResultadoParseoCsv(
        IReadOnlyList<MovimientoCsvDto> Movimientos,
        IReadOnlyList<ErrorCsv> Errores,
        int FilasLeidas)
    {
        public bool EsValido => Errores.Count == 0 && Movimientos.Count > 0;
    }

    public interface ICsvDeMovimientos
    {
        ResultadoParseoCsv Parsear(string contenido, FormatoCsv formato);
    }

    public record ImportarCsvRequest(
        string NombreArchivo,
        string Contenido,
        FormatoCsv Formato);

    public record ResultadoImportacionDto(
        bool Importado,
        bool ArchivoDuplicado,
        int? ImportacionId,
        int FilasLeidas,
        int FilasImportadas,
        int FilasDuplicadas,
        IReadOnlyList<ErrorCsv> Errores)
    {
        public static ResultadoImportacionDto Invalido(IReadOnlyList<ErrorCsv> errores, int filasLeidas)
            => new(false, false, null, filasLeidas, 0, 0, errores);

        public static ResultadoImportacionDto Duplicada(int importacionId, int filasLeidas)
            => new(false, true, importacionId, filasLeidas, 0, 0, Array.Empty<ErrorCsv>());
    }

    public record ResultadoConciliacionDto(
        int Conciliados,
        int ConDiferencia,
        int Ambiguos,
        int SinMatch);

    public record RegistrarArqueoRequest(
        DateTime Fecha,
        decimal MontoContado,
        string? Observacion);

    public record ResultadoArqueoDto(
        int MovimientoExternoId,
        decimal SaldoEsperado,
        decimal MontoContado,
        decimal Diferencia,
        bool Conciliado,
        string? CuentaSugerida);

    public record MovimientoExternoDto(
        int MovimientoExternoId,
        string Origen,
        DateTime Fecha,
        decimal Monto,
        string? ReferenciaExterna,
        string? Descripcion,
        string Estado,
        int? PagoRegistradoId,
        decimal? MontoEsperado,
        decimal? Diferencia,
        string? CuentaSugerida);

    public record ImportacionResumenDto(
        int ImportacionId,
        string Formato,
        string NombreArchivo,
        DateTime ImportadoEn,
        int FilasLeidas,
        int FilasImportadas,
        int FilasDuplicadas);

    public record ResumenConciliacionDto(
        IReadOnlyList<MovimientoExternoDto> Movimientos,
        IReadOnlyList<ImportacionResumenDto> Importaciones,
        int Pendientes,
        int Conciliados,
        int ConDiferencia,
        int Ambiguos,
        decimal TotalDiferencias);

    public interface IConciliacionService
    {
        /// <summary>
        /// Importa un CSV en un lote idempotente (hash del archivo) y deduplica
        /// movimientos por (origen, referencia). No concilia: eso es un paso
        /// explícito para poder revisar el lote antes.
        /// </summary>
        Task<ResultadoImportacionDto> ImportarCsvAsync(ImportarCsvRequest request, CancellationToken ct = default);

        /// <summary>
        /// Matchea los movimientos pendientes/ambiguos contra los pagos
        /// aprobados sin conciliar. Un pago se usa una sola vez.
        /// </summary>
        Task<ResultadoConciliacionDto> ConciliarPendientesAsync(CancellationToken ct = default);

        /// <summary>
        /// Registra el arqueo de caja contra el saldo del ledger a esa fecha.
        /// Un arqueo no matchea con pagos: se concilia o queda con diferencia.
        /// </summary>
        Task<ResultadoArqueoDto> RegistrarArqueoAsync(RegistrarArqueoRequest request, CancellationToken ct = default);

        /// <summary>Panel de conciliación: movimientos recientes, lotes y totales.</summary>
        Task<ResumenConciliacionDto> ObtenerResumenAsync(CancellationToken ct = default);
    }
}
