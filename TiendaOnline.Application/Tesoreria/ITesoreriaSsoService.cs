namespace TiendaOnline.Application.Tesoreria
{
    /// <summary>
    /// Acceso al backoffice de Tesorería desde la tienda. El usuario logueado en
    /// la tienda recibe un redirect con un token firmado de corta vida; Tesorería
    /// lo valida y abre su propia sesión. La clave compartida es la misma del
    /// outbox (Tesoreria:ApiKey): no hay un secreto extra que rotar.
    /// </summary>
    public interface ITesoreriaSsoService
    {
        /// <summary>
        /// URL de acceso con token, o null si falta BaseUrl/ApiKey. El rol del
        /// backoffice se define acá (hoy: Aprobador para el admin de la tienda).
        /// </summary>
        string? ArmarUrlDeAcceso(int usuarioId, string nombre, string email, string rol);
    }
}
