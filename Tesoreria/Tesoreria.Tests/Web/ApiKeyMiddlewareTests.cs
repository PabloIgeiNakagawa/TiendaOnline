using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Tesoreria.Application.Common;
using Tesoreria.Web.Middleware;

namespace Tesoreria.Tests.Web
{
    /// <summary>
    /// Auth de la API por clave compartida: fail closed si la clave no está
    /// configurada, comparación en tiempo fijo y alcance solo a /api (el health
    /// del deploy queda anónimo).
    /// </summary>
    public class ApiKeyMiddlewareTests
    {
        private const string Clave = "clave-test";

        private static (ApiKeyMiddleware Sut, bool[] Llamado) Construir(string claveConfigurada)
        {
            var llamado = new bool[1];
            var sut = new ApiKeyMiddleware(
                _ =>
                {
                    llamado[0] = true;
                    return Task.CompletedTask;
                },
                Options.Create(new TesoreriaApiSettings { ApiKey = claveConfigurada }));

            return (sut, llamado);
        }

        private static DefaultHttpContext Contexto(string path, string? clave = null)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            context.Response.Body = new MemoryStream();

            if (clave is not null)
                context.Request.Headers[ApiKeyMiddleware.NombreHeader] = clave;

            return context;
        }

        [Fact]
        public async Task Api_SinClaveConfigurada_RechazaAunqueLaClaveCoincidaVacia()
        {
            var (sut, llamado) = Construir("");
            var context = Contexto("/api/eventos", "cualquiera");

            await sut.InvokeAsync(context);

            Assert.False(llamado[0]);
            Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        }

        [Fact]
        public async Task Api_SinHeader_Rechaza()
        {
            var (sut, llamado) = Construir(Clave);
            var context = Contexto("/api/eventos");

            await sut.InvokeAsync(context);

            Assert.False(llamado[0]);
            Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        }

        [Fact]
        public async Task Api_ClaveIncorrecta_Rechaza()
        {
            var (sut, llamado) = Construir(Clave);
            var context = Contexto("/api/balance", "clave-mala");

            await sut.InvokeAsync(context);

            Assert.False(llamado[0]);
            Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        }

        [Fact]
        public async Task Api_ClaveCorrecta_Pasa()
        {
            var (sut, llamado) = Construir(Clave);
            var context = Contexto("/api/eventos", Clave);

            await sut.InvokeAsync(context);

            Assert.True(llamado[0]);
            Assert.NotEqual(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        }

        [Fact]
        public async Task Api_ConCookieDelBackoffice_PasaSinClave()
        {
            var (sut, llamado) = Construir(Clave);
            var context = Contexto("/api/balance");
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.Name, "Pablo") }, "CookieAuth"));

            await sut.InvokeAsync(context);

            Assert.True(llamado[0]);
            Assert.NotEqual(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        }

        [Fact]
        public async Task Health_NoPideClave_Pasa()
        {
            var (sut, llamado) = Construir(Clave);
            var context = Contexto("/health");

            await sut.InvokeAsync(context);

            Assert.True(llamado[0]);
        }
    }
}
