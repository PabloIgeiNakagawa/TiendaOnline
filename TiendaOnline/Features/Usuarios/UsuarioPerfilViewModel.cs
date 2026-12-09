namespace TiendaOnline.Features.Usuarios
{
    public class UsuarioPerfilViewModel
    {
        public int UsuarioId { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Apellido { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Telefono { get; set; }
        public string Direccion { get; set; } = string.Empty;
        public DateTime? FechaNacimiento { get; set; }
        public DateTime FechaCreacion { get; set; }
        public bool Activo { get; set; }
        public DateTime? UltimaFechaBaja { get; set; }
        public DateTime? UltimaFechaAlta { get; set; }

        public int CantidadPedidos { get; set; }
        public decimal TotalGastado { get; set; }

        public List<DireccionViewModel> Direcciones { get; set; } = new();

        // Estado del segundo factor (solo se consulta para el rol Administrador).
        public bool DosFactoresHabilitado { get; set; }
    }
}
