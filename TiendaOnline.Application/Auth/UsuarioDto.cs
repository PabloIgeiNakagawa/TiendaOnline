namespace TiendaOnline.Application.Auth
{
    public class UsuarioDto
    {
        public int UsuarioId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Apellido { get; set; } = string.Empty;
        public string Telefono { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Rol { get; set; } = string.Empty;
        public bool Activo { get; set; }

        /// <summary>El login del panel exige el segundo factor cuando está activo.</summary>
        public bool DosFactoresHabilitado { get; set; }
    }
}
