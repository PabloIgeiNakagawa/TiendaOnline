using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TiendaOnline.Application.Common.Settings;
using TiendaOnline.Application.Tesoreria;

namespace TiendaOnline.Infrastructure.Services.Tesoreria
{
    /// <summary>
    /// Firma el token de acceso al backoffice: base64url(payload).base64url(HMAC-SHA256).
    /// El payload viaja legible (no lleva datos sensibles) y la firma con la clave
    /// compartida garantiza que solo la tienda puede emitirlo. Vida corta: el token
    /// se usa una vez, en el redirect, y muere a los 2 minutos. Cada token lleva un
    /// nonce (jti) que Tesorería consume al validarlo: reusarlo no vuelve a abrir sesión.
    /// </summary>
    public class TesoreriaSsoService : ITesoreriaSsoService
    {
        private static readonly TimeSpan ValidezDelToken = TimeSpan.FromMinutes(2);

        private readonly TesoreriaSettings _settings;

        public TesoreriaSsoService(IOptions<TesoreriaSettings> settings)
        {
            _settings = settings.Value;
        }

        public string? ArmarUrlDeAcceso(int usuarioId, string nombre, string email, string rol)
        {
            if (string.IsNullOrWhiteSpace(_settings.BaseUrl) || string.IsNullOrWhiteSpace(_settings.ApiKey))
                return null;

            var payload = JsonSerializer.Serialize(new
            {
                jti = Guid.NewGuid().ToString("N"),
                sub = usuarioId,
                nombre,
                email,
                rol,
                exp = DateTimeOffset.UtcNow.Add(ValidezDelToken).ToUnixTimeSeconds()
            });

            var payloadCodificado = Base64Url(Encoding.UTF8.GetBytes(payload));
            var firma = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(_settings.ApiKey),
                Encoding.UTF8.GetBytes(payloadCodificado));

            var token = $"{payloadCodificado}.{Base64Url(firma)}";
            return $"{_settings.BaseUrl.TrimEnd('/')}/sso?token={Uri.EscapeDataString(token)}";
        }

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
    }
}
