namespace Tesoreria.Application.Contabilidad
{
    public record AsientoResumenDto(
        int AsientoId,
        DateTime Fecha,
        string Descripcion,
        string Origen,
        decimal Total,
        int CantidadLineas);

    public record LineaAsientoDto(
        int CuentaId,
        string CuentaCodigo,
        string CuentaNombre,
        decimal Debe,
        decimal Haber);

    public record AsientoDetalleDto(
        int AsientoId,
        DateTime Fecha,
        string Descripcion,
        string Origen,
        string? ReferenciaExterna,
        string? CreadoPor,
        IReadOnlyList<LineaAsientoDto> Lineas,
        decimal TotalDebe,
        decimal TotalHaber);

    public record SaldoCuentaDto(
        string Codigo,
        string Nombre,
        string Tipo,
        decimal Debe,
        decimal Haber,
        decimal Saldo);

    public record BalanceDto(
        IReadOnlyList<SaldoCuentaDto> Cuentas,
        decimal TotalDebe,
        decimal TotalHaber);

    public interface IAsientoQueryService
    {
        /// <summary>
        /// Listado de asientos. Un 'hasta' sin hora (medianoche) incluye el día
        /// completo; con hora explícita es un límite literal.
        /// </summary>
        Task<List<AsientoResumenDto>> ObtenerAsientosAsync(
            int? cuentaId = null,
            DateTime? desde = null,
            DateTime? hasta = null,
            CancellationToken ct = default);

        Task<AsientoDetalleDto?> ObtenerAsientoAsync(int asientoId, CancellationToken ct = default);

        /// <summary>Balance de sumas y saldos: Debe, Haber y saldo natural por cuenta.</summary>
        Task<BalanceDto> ObtenerBalanceAsync(CancellationToken ct = default);
    }
}
