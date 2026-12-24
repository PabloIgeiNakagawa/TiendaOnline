namespace TiendaOnline.Application.Resenas.Common
{
    /// <summary>
    /// Reseña pública visible en la ficha: el autor llega abreviado
    /// ("Nombre I.") para no exponer el apellido completo ni el email.
    /// </summary>
    public record ResenaDto(
        int ResenaProductoId,
        string Autor,
        int Puntuacion,
        string? Comentario,
        DateTime FechaCreacion);

    /// <summary>Reseña propia precargada en el formulario de la ficha (editable).</summary>
    public record MiResenaDto(
        int Puntuacion,
        string? Comentario);

    /// <summary>Resumen público de la ficha: promedio redondeado a un decimal y total.</summary>
    public record ResumenResenasDto(
        decimal Promedio,
        int Total,
        List<ResenaDto> Resenas);

    /// <summary>Estado del usuario logueado frente a las reseñas de un producto.</summary>
    public record EstadoResenaUsuarioDto(
        bool PuedeResenar,
        MiResenaDto? MiResena);

    /// <summary>Resultado de guardar: true si la reseña es nueva (false si editó la propia).</summary>
    public record ResultadoResena(bool EsNueva);
}
