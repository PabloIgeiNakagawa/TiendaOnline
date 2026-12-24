namespace Tesoreria.Web.Extensions
{
    /// <summary>
    /// Cabeceras de seguridad del backoffice. La CSP deja el JavaScript
    /// únicamente en archivos propios; los estilos admiten inline (Angular
    /// Material los usa) y Google Fonts se declara como único origen externo.
    /// El referer no se envía nunca: el token del SSO viaja en la query de /sso
    /// y no debe filtrarse a pedidos posteriores. Las respuestas del SSO y de
    /// la API no se cachean.
    /// </summary>
    public static class StartupSecurityHeadersExtensions
    {
        private const string PoliticaCsp =
            "default-src 'self'; " +
            "script-src 'self'; " +
            "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
            "font-src 'self' https://fonts.gstatic.com; " +
            "img-src 'self' data:; " +
            "connect-src 'self'; " +
            "form-action 'self'; " +
            "object-src 'none'; " +
            "base-uri 'self'; " +
            "frame-ancestors 'none';";

        public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
        {
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers.ContentSecurityPolicy = PoliticaCsp;

                var path = context.Request.Path;
                if (path.StartsWithSegments("/sso") || path.StartsWithSegments("/api"))
                {
                    context.Response.Headers.CacheControl = "no-store, no-cache";
                    context.Response.Headers.Pragma = "no-cache";
                    context.Response.Headers.Expires = "Thu, 01 Jan 1970 00:00:00 GMT";
                }

                await next();
            });

            return app;
        }
    }
}
