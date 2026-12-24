using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tesoreria.Application.Common
{
    /// <summary>
    /// Identidad que la tienda certifica en el token de acceso al backoffice.
    /// TokenId es el nonce (jti) de un solo uso que el consumidor debe recordar
    /// para rechazar el reuso; Expiracion es el instante en que el token muere.
    /// </summary>
    public record ClaimsSso(int UsuarioId, string Nombre, string Email, string Rol, string TokenId, DateTimeOffset Expiracion);

    /// <summary>
    /// Validación del token de SSO emitido por la tienda. Formato compacto:
    /// base64url(payload).base64url(HMAC-SHA256 del payload codificado), firmado
    /// con la misma clave compartida del outbox. Un token vencido, alterado, sin
    /// nonce o firmado con otra clave no produce identidad: nunca se abre la sesión.
    /// </summary>
    public static class TokenSso
    {
        public static ClaimsSso? Validar(string? token, string? clave, DateTimeOffset? ahora = null)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(clave))
                return null;

            var partes = token.Split('.');
            if (partes.Length != 2 || partes[0].Length == 0 || partes[1].Length == 0)
                return null;

            var payload = DecodificarBase64Url(partes[0]);
            var firma = DecodificarBase64Url(partes[1]);
            if (payload is null || firma is null)
                return null;

            var esperada = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(clave),
                Encoding.UTF8.GetBytes(partes[0]));

            if (!CryptographicOperations.FixedTimeEquals(esperada, firma))
                return null;

            try
            {
                using var documento = JsonDocument.Parse(payload);
                var raiz = documento.RootElement;

                if (!raiz.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var expiracionUnix))
                    return null;

                if (expiracionUnix <= (ahora ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds())
                    return null;

                if (expiracionUnix > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                    return null;

                if (!raiz.TryGetProperty("jti", out var jtiElemento) || jtiElemento.ValueKind != JsonValueKind.String)
                    return null;

                var tokenId = jtiElemento.GetString();
                if (string.IsNullOrWhiteSpace(tokenId))
                    return null;

                if (!raiz.TryGetProperty("sub", out var sub) || !sub.TryGetInt32(out var usuarioId))
                    return null;

                var nombre = raiz.TryGetProperty("nombre", out var n) ? n.GetString() ?? "" : "";
                var email = raiz.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
                var rol = raiz.TryGetProperty("rol", out var r) ? r.GetString() ?? "" : "";

                if (string.IsNullOrWhiteSpace(rol))
                    return null;

                return new ClaimsSso(usuarioId, nombre, email, rol, tokenId, DateTimeOffset.FromUnixTimeSeconds(expiracionUnix));
            }
            catch (JsonException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static byte[]? DecodificarBase64Url(string valor)
        {
            var base64 = valor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');

            try
            {
                return Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
