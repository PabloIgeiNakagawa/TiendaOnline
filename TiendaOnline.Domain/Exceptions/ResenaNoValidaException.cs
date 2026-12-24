namespace TiendaOnline.Domain.Exceptions
{
    /// <summary>
    /// Guard de una reseña de producto: sin compra entregada, puntuación fuera
    /// de 1..5 o comentario demasiado largo. El Message es curado para UI.
    /// </summary>
    public class ResenaNoValidaException : DomainException
    {
        public ResenaNoValidaException(string message) : base(message) { }
    }
}
