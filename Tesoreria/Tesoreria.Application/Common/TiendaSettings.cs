namespace Tesoreria.Application.Common
{
    /// <summary>
    /// URL pública de la tienda que el backoffice usa para el botón "Volver a
    /// la tienda" (se le agrega /admin). Sin valor el botón no se muestra.
    /// </summary>
    public class TiendaSettings
    {
        public string BaseUrl { get; set; } = "https://techstoreargentina.runasp.net";
    }
}
