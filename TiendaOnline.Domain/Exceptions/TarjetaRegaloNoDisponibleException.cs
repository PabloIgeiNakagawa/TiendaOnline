namespace TiendaOnline.Domain.Exceptions
{
    /// <summary>La tarjeta no existe, está anulada/vencida/agotada o no alcanza para el canje.</summary>
    public class TarjetaRegaloNoDisponibleException : DomainException
    {
        public TarjetaRegaloNoDisponibleException(string message) : base(message) { }
    }
}
