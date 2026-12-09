namespace TiendaOnline.Features.Shared
{
    /// <summary>
    /// Keys de Session tipadas. El login con 2FA deja el usuario pendiente hasta
    /// que el código valida; el alta guarda el secreto entre el GET y el POST de
    /// confirmación (nunca viaja en el form).
    /// </summary>
    public static class SesionKeys
    {
        public const string DosFactoresUsuarioId = "2fa:usuario";

        public static string DosFactoresSecreto(int usuarioId) => $"2fa:secreto:{usuarioId}";
    }
}
