namespace TiendaOnline.Extensions
{
    /// <summary>
    /// Cabeceras de seguridad de todo el sitio. La CSP deja el JavaScript
    /// únicamente en archivos propios: no hay scripts inline ejecutables ni
    /// librerías externas (Bootstrap, jQuery, Chart.js y Leaflet se sirven
    /// desde wwwroot). Los estilos admiten inline porque las vistas usan
    /// atributos style y el tema inyecta un bloque con los colores de AppSettings.
    /// </summary>
    public static class StartupSecurityHeadersExtensions
    {
        private const string PoliticaCsp =
            "default-src 'self'; " +
            "script-src 'self'; " +
            "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
            "font-src 'self' https://fonts.gstatic.com; " +
            "img-src 'self' data: https://res.cloudinary.com https://tile.openstreetmap.org; " +
            "connect-src 'self'; " +
            "frame-src https://maps.google.com https://www.google.com; " +
            "form-action 'self' https://mercadopago.com.ar https://*.mercadopago.com.ar https://mercadopago.com https://*.mercadopago.com; " +
            "object-src 'none'; " +
            "base-uri 'self'; " +
            "frame-ancestors 'self';";

        public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
        {
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                // El repartidor comparte su ubicación desde el panel: el permiso
                // se habilita solo para el propio sitio, no para terceros.
                context.Response.Headers["Permissions-Policy"] = "geolocation=(self), microphone=(), camera=()";
                context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";

                // El dashboard de Hangfire arma su HTML con scripts y estilos
                // propios inline; la CSP lo dejaría sin funcionar. Es una
                // pantalla de administración, no una página pública.
                if (!context.Request.Path.StartsWithSegments("/hangfire"))
                {
                    context.Response.Headers.ContentSecurityPolicy = PoliticaCsp;
                }

                await next();
            });

            return app;
        }
    }
}
