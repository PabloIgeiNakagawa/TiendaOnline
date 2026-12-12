namespace Tesoreria.Application.Common
{
    /// <summary>
    /// Clave compartida con la tienda para el endpoint de ingesta. Sin clave
    /// configurada la API rechaza todo (fail closed): un entorno mal configurado
    /// no queda abierto.
    /// </summary>
    public class TesoreriaApiSettings
    {
        public string ApiKey { get; set; } = string.Empty;
    }
}
