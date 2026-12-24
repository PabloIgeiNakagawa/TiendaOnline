using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace TiendaOnline.Extensions
{
    public static class StartupRateLimitingExtensions
    {
        public static IServiceCollection AddRateLimitingConfig(this IServiceCollection services, IHostEnvironment environment)
        {
            // En los hosts de test (WebApplicationFactory) todos los requests salen de
            // la misma IP y las suites disparan varios POSTs seguidos a los mismos
            // endpoints: es simulación, no fuerza bruta real. El margen de test sube
            // los techos para que el límite de producción no convierta POSTs legítimos
            // de la suite en 429 casuales; en Development/Production quedan intactos.
            var margenDeTest = environment.IsEnvironment("Testing");
            int Techo(int techoReal) => margenDeTest ? techoReal * 100 : techoReal;

            services.AddRateLimiter(options =>
            {
                // Cada política lleva su propio contador por cliente: el usuario
                // autenticado (UseRateLimiter corre después de UseAuthentication)
                // o la IP remota si no hay sesión. Un bucket global por política
                // dejaría que un cliente agote el cupo de todos los demás.
                void LimitarPorCliente(string politica, int techo)
                {
                    options.AddPolicy(politica, httpContext =>
                    {
                        var particion = ClaveDeParticion(httpContext);
                        return RateLimitPartition.GetFixedWindowLimiter(particion, _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = Techo(techo),
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        });
                    });
                }

                LimitarPorCliente("login", 10);
                LimitarPorCliente("registro", 5);
                LimitarPorCliente("checkout", 5);
                LimitarPorCliente("carrito", 30);

                // Corazón de favoritos: mismo techo que el carrito (un usuario
                // navegando toca varios corazones por minuto).
                LimitarPorCliente("favoritos", 30);

                // Reseñas de producto (POST /Resenas/Guardar): 5 por minuto. El
                // comentario es texto libre: el techo corta el spam sin molestar
                // a quien publica o edita su reseña.
                LimitarPorCliente("resenas", 5);

                LimitarPorCliente("comprobante", 10);
                LimitarPorCliente("subir-comprobante", 5);
                LimitarPorCliente("olvide-password", 5);

                // Cambio de contraseña desde el perfil: 5 por minuto (fuerza bruta
                // contra la contraseña actual: el form verifica el hash viejo en cada envío)
                LimitarPorCliente("cambiar-password", 5);

                // Latido GPS del repartidor: el cliente manda una posición cada 30 s
                // mientras comparte ubicación (una pestaña abierta gasta ~2/min).
                LimitarPorCliente("ubicacion", 20);

                // Código 2FA del login admin: 5 intentos por minuto (fuerza bruta
                // contra 6 dígitos con ventana de 90 s no tiene margen real).
                LimitarPorCliente("dos-factores", 5);

                // Validación en vivo del código de gift card en el checkout: 10 por
                // minuto por cliente (el código es material de canje con 60 bits de
                // entropía, pero el techo corta cualquier barrido automatizado).
                LimitarPorCliente("tarjeta-regalo-validar", 10);

                // Compra online de gift cards (POST /gift-card/comprar): mismo techo
                // que el checkout (5 por minuto).
                LimitarPorCliente("tarjeta-regalo-compra", 5);

                options.RejectionStatusCode = 429;
                options.OnRejected = (context, token) =>
                {
                    var httpContext = context.HttpContext;
                    // Cada rechazo queda registrado: es la señal visible de fuerza bruta
                    // contra login/registro, hoy solo haría un redirect que nadie ve.
                    var logger = httpContext.RequestServices
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger("TiendaOnline.RateLimit");
                    logger.LogWarning("Rate limit excedido: {Path} desde {IP}",
                        httpContext.Request.Path,
                        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");

                    httpContext.Response.Redirect("/Home/Error429");
                    return new ValueTask();
                };

                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        ClaveDeIp(httpContext),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = Techo(100),
                            Window = TimeSpan.FromMinutes(1)
                        }));
            });

            return services;
        }

        /// <summary>
        /// Clave que particiona los límites de cada endpoint: el usuario
        /// autenticado cuando hay sesión y la IP remota para anónimos.
        /// </summary>
        public static string ClaveDeParticion(HttpContext httpContext)
        {
            var usuarioId = httpContext.User.Identity?.IsAuthenticated == true
                ? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                : null;

            return !string.IsNullOrWhiteSpace(usuarioId)
                ? $"usuario:{usuarioId}"
                : $"ip:{ClaveDeIp(httpContext)}";
        }

        public static string ClaveDeIp(HttpContext httpContext)
            => httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
