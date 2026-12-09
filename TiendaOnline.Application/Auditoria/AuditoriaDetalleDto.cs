namespace TiendaOnline.Application.Auditoria
{
    public class AuditoriaDetalleDto
    {
        public string Accion { get; set; } = string.Empty;
        public string TablaAfectada { get; set; } = string.Empty;
        public string DatosAnteriores { get; set; } = string.Empty;
        public string DatosNuevos { get; set; } = string.Empty;
        public string EntidadId { get; set; } = string.Empty;
    }
}
