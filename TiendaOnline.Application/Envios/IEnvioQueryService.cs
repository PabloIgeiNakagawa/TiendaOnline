namespace TiendaOnline.Application.Envios
{
    /// <summary>
    /// Lecturas de zonas de envío. Único punto donde vive la tarifa de envío a domicilio:
    /// el costo se cotiza contra la tabla de zonas (editable desde el panel de admin).
    /// </summary>
    public interface IEnvioQueryService
    {
        /// <summary>
        /// Costo de envío a domicilio a la provincia para un subtotal de productos dado.
        /// Provincia desconocida (sin fila) usa el costo inicial sembrado per defecto.
        /// Zona deshabilitada → Permitida = false (el umbral no la habilita).
        /// Si el subtotal alcanza el umbral configurado, el costo es 0 y EnvioGratis = true.
        /// El match es insensible a mayúsculas y espacios.
        /// </summary>
        Task<CotizacionEnvioDto> CotizarEnvioAsync(string? provincia, decimal subtotal = 0m, CancellationToken ct = default);

        /// <summary>Umbral de subtotal de productos para envío gratis a domicilio; 0 = deshabilitado.</summary>
        Task<decimal> ObtenerEnvioGratisDesdeAsync();

        /// <summary>Vista del panel de envíos: todas las zonas, ordenadas por provincia.</summary>
        Task<List<ZonaEnvioDto>> ObtenerZonasAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// Cotización de un despacho a domicilio. Costo es lo que se cobra (0 si EnvioGratis).
    /// EnvioGratisDesde es el umbral vigente (0 = envío gratis por monto deshabilitado).
    /// </summary>
    public record CotizacionEnvioDto(
        decimal Costo,
        bool Permitida,
        bool EsCostoDefecto,
        bool EnvioGratis = false,
        decimal EnvioGratisDesde = 0m);

    /// <summary>Fila del panel de envíos.</summary>
    public record ZonaEnvioDto(int ZonaEnvioId, string Provincia, decimal Costo, bool Activa);
}
