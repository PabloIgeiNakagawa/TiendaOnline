using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using TiendaOnline.Extensions;

namespace TiendaOnline.Tests.Web
{
    /// <summary>
    /// Los límites por endpoint se particionan por cliente: el usuario
    /// autenticado cuando hay sesión y la IP remota para anónimos. Dos clientes
    /// distintos nunca comparten el mismo contador.
    /// </summary>
    public class RateLimitingParticionTests
    {
        private static DefaultHttpContext Contexto(string ip, int? usuarioId = null)
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(ip);

            if (usuarioId.HasValue)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim(ClaimTypes.NameIdentifier, usuarioId.Value.ToString()) },
                    "CookieAuth"));
            }

            return context;
        }

        [Fact]
        public void ClaveDeParticion_UsuarioAutenticado_UsaElUsuario()
        {
            Assert.Equal("usuario:42", StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.1", usuarioId: 42)));
        }

        [Fact]
        public void ClaveDeParticion_Anonimo_UsaLaIp()
        {
            Assert.Equal("ip:10.0.0.1", StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.1")));
        }

        [Fact]
        public void ClaveDeParticion_MismaIpDistintosUsuarios_ParticionesDistintas()
        {
            var uno = StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.1", usuarioId: 1));
            var otro = StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.1", usuarioId: 2));

            Assert.NotEqual(uno, otro);
        }

        [Fact]
        public void ClaveDeParticion_AnonimosEnDistintasIps_ParticionesDistintas()
        {
            var uno = StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.1"));
            var otro = StartupRateLimitingExtensions.ClaveDeParticion(Contexto("10.0.0.2"));

            Assert.NotEqual(uno, otro);
        }

        [Fact]
        public void ClaveDeParticion_SinIpRemota_UsaUnknownEstable()
        {
            var context = new DefaultHttpContext();

            Assert.Equal("ip:unknown", StartupRateLimitingExtensions.ClaveDeParticion(context));
        }
    }
}
