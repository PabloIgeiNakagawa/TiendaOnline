namespace Tesoreria.Application.Eventos
{
    public enum ResultadoIngesta
    {
        /// <summary>Evento nuevo: se contabilizó.</summary>
        Aplicado,

        /// <summary>Ya estaba procesado (mismo EventoId o mismo movimiento económico): no se toca nada.</summary>
        Duplicado,

        /// <summary>Tipo de evento que esta versión no conoce.</summary>
        TipoDesconocido,

        /// <summary>Payload inválido o incoherente con el ledger: no se contabiliza.</summary>
        Invalido
    }

    public record ResultadoEvento(ResultadoIngesta Resultado, string? Detalle = null)
    {
        public static ResultadoEvento Aplicado() => new(ResultadoIngesta.Aplicado);
        public static ResultadoEvento Duplicado(string? detalle = null) => new(ResultadoIngesta.Duplicado, detalle);
        public static ResultadoEvento Invalido(string detalle) => new(ResultadoIngesta.Invalido, detalle);
        public static ResultadoEvento TipoDesconocido(string detalle) => new(ResultadoIngesta.TipoDesconocido, detalle);
    }

    public interface IEventoIngestaService
    {
        /// <summary>
        /// Procesa un evento de la tienda de forma idempotente: registra el evento
        /// y su asiento en una sola transacción. Un duplicado no mueve plata.
        /// </summary>
        Task<ResultadoEvento> ProcesarAsync(EventoEntranteDto evento, CancellationToken ct = default);
    }
}
