namespace TiendaOnline.Application.Usuarios.Queries
{
    public class UsuarioPerfilDto
    {
        public int UsuarioId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Apellido { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Telefono { get; set; } = string.Empty;
        public string Direccion { get; set; } = string.Empty;
        public DateTime? FechaNacimiento { get; set; }
        public DateTime FechaCreacion { get; set; }
        public bool Activo { get; set; }
        public DateTime? UltimaFechaBaja { get; set; }
        public DateTime? UltimaFechaAlta { get; set; }

        // En duda
        public int CantidadPedidos { get; set; }
        public decimal TotalGastado { get; set; }
    }
}
