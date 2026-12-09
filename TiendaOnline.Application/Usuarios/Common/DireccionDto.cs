namespace TiendaOnline.Application.Usuarios.Common
{
    public class DireccionDto
    {
        public int DireccionId { get; set; }
        public int UsuarioId { get; set; }
        public string Etiqueta { get; set; } = string.Empty;
        public string Calle { get; set; } = string.Empty;
        public string Numero { get; set; } = string.Empty;
        public string? Piso { get; set; }
        public string? Departamento { get; set; }
        public string Localidad { get; set; } = string.Empty;
        public string Provincia { get; set; } = string.Empty;
        public string CodigoPostal { get; set; } = string.Empty;
        public string? Observaciones { get; set; }
        public bool EsPrincipal { get; set; }
        public bool Activo { get; set; }
    }
}
