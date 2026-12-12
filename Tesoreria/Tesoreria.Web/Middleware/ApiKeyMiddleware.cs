using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tesoreria.Application.Common;

namespace Tesoreria.Web.Middleware
{
    /// <summary>
    /// Autenticación de la API interna por clave compartida. Se aplica a todo
    /// /api: la tienda la usa para publicar eventos y el backoffice la
    /// reemplazará por autenticación de usuarios cuando llegue su fase.
    /// Sin clave configurada no pasa nada (fail closed) y la comparación es de
    /// tiempo fijo para no filtrar la clave por timing.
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
