namespace TiendaOnline.Domain.Exceptions
{
    /// <summary>El código TOTP o de recuperación no es válido (o ya se usó). El Message es curado para UI.</summary>
    public class CodigoDosFactoresInvalidoException : DomainException
    {
        public CodigoDosFactoresInvalidoException(string message) : base(message) { }
    }
}
