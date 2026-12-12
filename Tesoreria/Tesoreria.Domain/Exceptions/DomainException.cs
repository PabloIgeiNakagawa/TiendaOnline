namespace Tesoreria.Domain.Exceptions
{
    /// <summary>
    /// Excepción de negocio del dominio contable. El mensaje está curado para
    /// diagnóstico interno; la API no expone stack traces.
    /// </summary>
    public abstract class DomainException : Exception
    {
        protected DomainException(string message) : base(message) { }
    }
}
