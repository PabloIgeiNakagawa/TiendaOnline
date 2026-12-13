using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tesoreria.Application.Common;

namespace Tesoreria.Web.Middleware
{
    /// <summary>
    /// Autenticación de la API interna. Se aplica a todo /api y acepta dos
    /// identidades: la clave compartida (máquina: la tienda publica eventos) o
    /// la cookie del backoffice firmada por el SSO. Sin clave configurada no
    /// pasa nada (fail closed) y la comparación es de tiempo fijo para no
    /// filtrar la clave por timing.
    /// </summary>
    public class ApiKeyMiddleware
    {
        public const string NombreHeader = "X-Api-Key";

        private readonly RequestDelegate _next;
        private readonly TesoreriaApiSettings _settings;

        public ApiKeyMiddleware(RequestDelegate next, IOptions<TesoreriaApiSettings> settings)
        {
            _next = next;
            _settings = settings.Value;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (!context.Request.Path.StartsWithSegments("/api"))
            {
                await _next(context);
                return;
            }

            // El backoffice ya autenticó por cookie (UseAuthentication corre antes).
            if (context.User.Identity?.IsAuthenticated == true)
            {
                await _next(context);
                return;
            }

            var recibida = context.Request.Headers[NombreHeader].FirstOrDefault();

            if (!ClaveValida(recibida))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "No autorizado." });
                return;
            }

            await _next(context);
        }

        private bool ClaveValida(string? recibida)
        {
            if (string.IsNullOrEmpty(_settings.ApiKey) || string.IsNullOrEmpty(recibida))
                return false;

            var esperada = Encoding.UTF8.GetBytes(_settings.ApiKey);
            var provista = Encoding.UTF8.GetBytes(recibida);

            return CryptographicOperations.FixedTimeEquals(esperada, provista);
        }
    }
}
