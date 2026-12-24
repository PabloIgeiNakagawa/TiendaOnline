namespace TiendaOnline.Application.Resenas.Commands
{
    public record GuardarResenaDto(
        int ProductoId,
        int Puntuacion,
        string? Comentario);
}
