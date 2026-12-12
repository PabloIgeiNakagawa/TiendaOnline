namespace Tesoreria.Domain.Exceptions
{
    /// <summary>
    /// Un asiento intentó violar las invariantes del ledger (líneas, lados o
    /// balance). Es un error de programación o de datos: nunca se persiste.
    /// </summary>
    public sealed class AsientoInvalidoException : DomainException
    {
        public AsientoInvalidoException(string message) : base(message) { }
    }
}
