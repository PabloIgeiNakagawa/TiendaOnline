namespace TiendaOnline.Application.Auditoria
{
    public class AuditoriaListaDto
    {
        public int AuditoriaId { get; set; }
        public DateTime Fecha { get; set; }
        public string Accion { get; set; } = string.Empty;
        public string TablaAfectada { get; set; } = string.Empty;
        public string EntidadId { get; set; } = string.Empty;
        public string UsuarioNombreCompleto { get; set; } = string.Empty;
        public string? UsuarioEmail { get; set; }
    }
}
