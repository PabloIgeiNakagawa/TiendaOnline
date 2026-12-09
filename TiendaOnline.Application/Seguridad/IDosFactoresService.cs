namespace TiendaOnline.Application.Seguridad
{
    /// <summary>
    /// Segundo factor (TOTP) del panel admin. El alta vive separada del login:
    /// el secreto se confirma con un código antes de quedar habilitado y los
    /// códigos de recuperación se devuelven una sola vez, en texto plano.
    /// </summary>
    public interface IDosFactoresService
    {
        Task<bool> EstaHabilitadoAsync(int usuarioId, CancellationToken ct = default);

        /// <summary>Genera secreto + link otpauth (todavía no toca la base).</summary>
        Task<ConfiguracionDosFactoresDto> GenerarConfiguracionAsync(int usuarioId, CancellationToken ct = default);

        /// <summary>
        /// Valida el código contra el secreto pendiente y, si es correcto, habilita
        /// el 2FA y devuelve los códigos de recuperación en texto plano (única vez).
        /// </summary>
        Task<List<string>> ConfirmarActivacionAsync(int usuarioId, string secreto, string codigo, CancellationToken ct = default);

        /// <summary>Desactiva el 2FA: exige la contraseña actual y borra los códigos.</summary>
        Task DesactivarAsync(int usuarioId, string password, CancellationToken ct = default);

        /// <summary>
        /// Verifica un código del login: primero TOTP, después un código de
        /// recuperación (se marca usado al aceptarlo).
        /// </summary>
        Task<bool> ValidarCodigoAsync(int usuarioId, string codigo, CancellationToken ct = default);
    }
}
