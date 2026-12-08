namespace TiendaOnline.Domain.Exceptions
{
    /// <summary>
    /// Guard del ABM de características de categoría: categoría inexistente,
    /// nombre vacío o duplicado en la misma categoría, orden negativo o
    /// definición inexistente. El Message está curado para el panel.
    /// </summary>
    public class CaracteristicaNoValidaException : DomainException
    {
        public CaracteristicaNoValidaException(string message)
            : base(message)
        {
        }
    }
}
