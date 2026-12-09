namespace TiendaOnline.Application.Usuarios.Commands
{
    public class UsuarioUpdateDto
    {
        public int UsuarioId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Apellido { get; set; } = string.Empty;
        public string Telefono { get; set; } = string.Empty;
    }
}
