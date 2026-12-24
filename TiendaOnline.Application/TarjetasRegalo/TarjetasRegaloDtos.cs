using TiendaOnline.Domain.Entities;

namespace TiendaOnline.Application.TarjetasRegalo
{
    public record MontoTarjetaRegaloDto(int MontoTarjetaRegaloId, decimal Monto, bool Activo, int Orden);

    public record CrearMontoTarjetaRegaloDto(decimal Monto, int Orden);

    public record EditarMontoTarjetaRegaloDto(decimal Monto, bool Activo, int Orden);

    public record TarjetaRegaloDto(
        int TarjetaRegaloId,
        string Codigo,
        string CodigoEnmascarado,
        decimal MontoInicial,
        decimal Saldo,
        EstadoTarjetaRegalo Estado,
        OrigenTarjetaRegalo Origen,
        DateTime FechaEmision,
        DateTime? FechaVencimiento,
        string DestinatarioNombre,
        string DestinatarioEmail,
        string? Mensaje,
        int? CompraTarjetaRegaloId,
        int? CompradorUsuarioId);

    public record MovimientoTarjetaRegaloDto(
        int MovimientoTarjetaRegaloId,
        TipoMovimientoTarjetaRegalo Tipo,
        decimal Monto,
        decimal SaldoResultante,
        int? PedidoId,
        DateTime Fecha,
        string? Detalle);

    /// <summary>Respuesta de la validación en vivo del checkout. Nunca revela por qué falló.</summary>
    public record ValidacionTarjetaRegaloDto(bool Valida, decimal Saldo, decimal MontoAplicable, string Mensaje);

    public record EmisionManualTarjetaRegaloDto(
        decimal Monto,
        string DestinatarioNombre,
        string DestinatarioEmail,
        string? Mensaje,
        DateTime? FechaVencimiento);

    public record CrearCompraTarjetaRegaloDto(
        int MontoTarjetaRegaloId,
        int Cantidad,
        string DestinatarioNombre,
        string DestinatarioEmail,
        string? Mensaje,
        MetodoPago MetodoPago);

    public record CompraTarjetaRegaloDto(
        int CompraTarjetaRegaloId,
        int UsuarioId,
        decimal MontoUnitario,
        int Cantidad,
        decimal Total,
        MetodoPago MetodoPago,
        EstadoCompraTarjetaRegalo Estado,
        string DestinatarioNombre,
        string DestinatarioEmail,
        string? Mensaje,
        DateTime FechaCompra,
        DateTime? FechaPago,
        string? ComprobanteUrl);

    public record CompraTarjetaRegaloPagoDto(
        int CompraTarjetaRegaloId,
        string EmailUsuario,
        string NombreUsuario,
        decimal MontoUnitario,
        int Cantidad,
        decimal Total,
        string Descripcion);

    public record CompraTarjetaRegaloListadoDto(
        int CompraTarjetaRegaloId,
        string CompradorNombre,
        string CompradorEmail,
        string DestinatarioEmail,
        decimal Total,
        int Cantidad,
        MetodoPago MetodoPago,
        EstadoCompraTarjetaRegalo Estado,
        DateTime FechaCompra,
        string? ComprobanteUrl);

    public record InstruccionesCompraTarjetaRegaloDto(
        int CompraTarjetaRegaloId,
        decimal Total,
        string Cbu,
        string Alias,
        string Titular);
}
