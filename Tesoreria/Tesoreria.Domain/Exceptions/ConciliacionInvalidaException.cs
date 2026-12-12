namespace Tesoreria.Domain.Exceptions
{
    /// <summary>
    /// Operación de conciliación inválida (arqueo con importe negativo, fecha
    /// faltante): rechazo de negocio, la API responde 400 sin tocar el libro.
    /// </summary>
    public sealed class ConciliacionInvalidaException : DomainException
    {
        public ConciliacionInvalidaException(string message) : base(message) { }
    }
}
