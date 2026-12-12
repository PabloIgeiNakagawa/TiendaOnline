namespace Tesoreria.Domain.Exceptions
{
    /// <summary>
    /// Evento recibido con datos incoherentes con el estado del ledger (monto
    /// que no cierra, método distinto al pago original, pedido inexistente).
    /// </summary>
    public sealed class EventoInvalidoException : DomainException
    {
        public EventoInvalidoException(string message) : base(message) { }
    }
}
