namespace TiendaOnline.Domain.Exceptions
{
    /// <summary>La compra o emisión de tarjeta de regalo no cumple las reglas de negocio.</summary>
    public class TarjetaRegaloNoValidaException : DomainException
    {
        public TarjetaRegaloNoValidaException(string message) : base(message) { }
    }
}
