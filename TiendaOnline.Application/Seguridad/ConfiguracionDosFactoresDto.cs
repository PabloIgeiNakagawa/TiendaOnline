namespace TiendaOnline.Application.Seguridad
{
    /// <summary>
    /// Datos para dar de alta el segundo factor: el secreto Base32 (para tipear
    /// a mano) y el link otpauth:// que abre el autenticador del teléfono.
    /// </summary>
    public record ConfiguracionDosFactoresDto(string Secreto, string OtpauthUri);
}
