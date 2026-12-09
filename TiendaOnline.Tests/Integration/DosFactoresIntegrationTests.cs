using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Seguridad;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Segundo factor del panel contra la app real: el login admin con 2FA corta
    /// en el challenge, el código TOTP y los de recuperación completan la sesión,
    /// el alta recién queda habilitada al confirmar un código y el flujo es solo
    /// para Administradores. El ambiente Testing no aplica el bypass de Development.
    /// </summary>
    [Collection("Integracion")]
    public class DosFactoresIntegrationTests : IClassFixture<TestApp>
    {
        private const string Clave = "Clave2FA123!";

        private readonly TestApp _app;

        public DosFactoresIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
            => Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

        private static string ExtraerSecreto(string html)
        {
            var coincidencia = Regex.Match(html, "user-select-all\">([A-Z2-7 ]+)</code>");
            Assert.True(coincidencia.Success, "La pantalla de confirmación no renderizó el secreto.");
            return coincidencia.Groups[1].Value.Replace(" ", "");
        }

        private static List<string> ExtraerCodigosDeRecuperacion(string html)
            => Regex.Matches(html, ">([A-Z2-9]{4}-[A-Z2-9]{4})<")
                .Select(c => c.Groups[1].Value)
                .Distinct()
                .ToList();

        /// <summary>Código de 6 dígitos que no valida en ninguna ventana del secreto.</summary>
        private static string CodigoInvalido(string secreto)
        {
            for (var i = 0; i < 1000; i++)
            {
                var candidato = (i * 7919 % 1_000_000).ToString("D6");
                if (!Totp.CodigoValido(secreto, candidato)) return candidato;
            }

            throw new InvalidOperationException("No se encontró un código inválido.");
        }

        private int SeedAdmin(string email, string clave, string? secreto = null, bool habilitado = false)
            => _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, email, Rol.Administrador);
                admin.Contrasena = new PasswordHasher<Usuario>().HashPassword(admin, clave);
                admin.TotpSecret = secreto;
                admin.DosFactoresHabilitado = habilitado;
                ctx.SaveChanges();
                return admin.UsuarioId;
            });

        private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string clave)
        {
            var pagina = await client.GetAsync("/Accounts/Login");
            Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);

            return await client.PostAsync("/Accounts/Login", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = ExtraerTokenAntiforgery(await pagina.Content.ReadAsStringAsync()),
                    ["Email"] = email,
                    ["Contrasena"] = clave
                }));
        }

        private static async Task<(string html, string token)> AbrirChallengeAsync(HttpClient client)
        {
            var challenge = await client.GetAsync("/Accounts/DosFactores");
            Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
            var html = await challenge.Content.ReadAsStringAsync();
            return (html, ExtraerTokenAntiforgery(html));
        }

        private static Task<HttpResponseMessage> EnviarCodigoAsync(HttpClient client, string token, string codigo)
            => client.PostAsync("/Accounts/DosFactores", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["Codigo"] = codigo
                }));

        private static string CookieDeRespuesta(HttpResponseMessage respuesta)
            => string.Join(";", respuesta.Headers.TryGetValues("Set-Cookie", out var valores) ? valores : Array.Empty<string>());

        [Fact]
        public async Task Login_AdminCon2FA_PideElCodigoYEntraConTotp()
        {
            _app.ResetMocks();
            var email = $"admin-totp-{Guid.NewGuid():N}@test.local";
            var secreto = Totp.GenerarSecreto();
            SeedAdmin(email, Clave, secreto, habilitado: true);
            var client = _app.CreateAnonymousClient();

            var login = await LoginAsync(client, email, Clave);

            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.Equal("/Accounts/DosFactores", login.Headers.Location?.OriginalString);

            var (html, token) = await AbrirChallengeAsync(client);
            Assert.Contains("Verificación en dos pasos", html);

            var verificacion = await EnviarCodigoAsync(client, token, Totp.GenerarCodigoActual(secreto));

            Assert.Equal(HttpStatusCode.Redirect, verificacion.StatusCode);
            Assert.Equal("/admin", verificacion.Headers.Location?.OriginalString);
            Assert.Contains("CookieAuth", CookieDeRespuesta(verificacion));
        }

        [Fact]
        public async Task DosFactores_CodigoInvalido_RechazaYDejaReintentar()
        {
            _app.ResetMocks();
            var email = $"admin-invalido-{Guid.NewGuid():N}@test.local";
            var secreto = Totp.GenerarSecreto();
            SeedAdmin(email, Clave, secreto, habilitado: true);
            var client = _app.CreateAnonymousClient();
            var login = await LoginAsync(client, email, Clave);
            Assert.Equal("/Accounts/DosFactores", login.Headers.Location?.OriginalString);
            var (_, token) = await AbrirChallengeAsync(client);

            var rechazo = await EnviarCodigoAsync(client, token, CodigoInvalido(secreto));

            Assert.Equal(HttpStatusCode.OK, rechazo.StatusCode);
            // Razor escapa los acentos del mensaje: se buscan los tramos ASCII.
            var cuerpoRechazo = await rechazo.Content.ReadAsStringAsync();
            Assert.Contains("no es v", cuerpoRechazo);
            Assert.Contains("lido o ya expir", cuerpoRechazo);
            Assert.DoesNotContain("CookieAuth", CookieDeRespuesta(rechazo));

            // El pendiente sigue en session: el challenge se puede reintentar.
            var (_, tokenReintento) = await AbrirChallengeAsync(client);
            var aceptado = await EnviarCodigoAsync(client, tokenReintento, Totp.GenerarCodigoActual(secreto));
            Assert.Equal(HttpStatusCode.Redirect, aceptado.StatusCode);
            Assert.Equal("/admin", aceptado.Headers.Location?.OriginalString);
        }

        [Fact]
        public async Task DosFactores_CodigoDeRecuperacion_EntraUnaSolaVez()
        {
            _app.ResetMocks();
            var email = $"admin-recuperacion-{Guid.NewGuid():N}@test.local";
            var secreto = Totp.GenerarSecreto();
            var codigoRecuperacion = CodigoDeRecuperacion.Generar();
            var adminId = SeedAdmin(email, Clave, secreto, habilitado: true);
            _app.WithDb(ctx =>
            {
                ctx.CodigosRecuperacion.Add(new CodigoRecuperacion
                {
                    UsuarioId = adminId,
                    CodigoHash = CodigoDeRecuperacion.Hashear(codigoRecuperacion)
                });
                ctx.SaveChanges();
                return true;
            });
            var client = _app.CreateAnonymousClient();
            Assert.Equal("/Accounts/DosFactores", (await LoginAsync(client, email, Clave)).Headers.Location?.OriginalString);
            var (_, token) = await AbrirChallengeAsync(client);

            var entrada = await EnviarCodigoAsync(client, token, codigoRecuperacion);

            Assert.Equal(HttpStatusCode.Redirect, entrada.StatusCode);
            Assert.Equal("/admin", entrada.Headers.Location?.OriginalString);
            _app.WithDb(ctx =>
            {
                var fila = ctx.CodigosRecuperacion.AsNoTracking()
                    .Single(c => c.UsuarioId == adminId && c.CodigoHash == CodigoDeRecuperacion.Hashear(codigoRecuperacion));
                Assert.True(fila.Usado);
                Assert.NotNull(fila.FechaUso);
                return true;
            });

            // Un segundo login con el mismo código no pasa: de un solo uso.
            var segundo = _app.CreateAnonymousClient();
            Assert.Equal("/Accounts/DosFactores", (await LoginAsync(segundo, email, Clave)).Headers.Location?.OriginalString);
            var (_, tokenSegundo) = await AbrirChallengeAsync(segundo);
            var reuso = await EnviarCodigoAsync(segundo, tokenSegundo, codigoRecuperacion);
            Assert.Equal(HttpStatusCode.OK, reuso.StatusCode);
            Assert.Contains("no es v", await reuso.Content.ReadAsStringAsync()); // Razor escapa los acentos
            Assert.Contains("lido o ya expir", await reuso.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task DosFactores_SinSesionPendiente_VuelveAlLogin()
        {
            _app.ResetMocks();
            var client = _app.CreateAnonymousClient();

            var get = await client.GetAsync("/Accounts/DosFactores");
            Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
            Assert.Equal("/Accounts/Login", get.Headers.Location?.OriginalString);

            // POST sin pendiente: el antiforgery pasa, el challenge no inventa sesión.
            var paginaLogin = await client.GetAsync("/Accounts/Login");
            var post = await client.PostAsync("/Accounts/DosFactores", new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = ExtraerTokenAntiforgery(await paginaLogin.Content.ReadAsStringAsync()),
                    ["Codigo"] = "123456"
                }));
            Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
            Assert.Equal("/Accounts/Login", post.Headers.Location?.OriginalString);
        }

        [Fact]
        public async Task Configurar2FA_Admin_ActivaYPideElCodigoEnElProximoLogin()
        {
            _app.ResetMocks();
            var email = $"admin-alta-{Guid.NewGuid():N}@test.local";
            var adminId = SeedAdmin(email, Clave);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var configurar = await client.GetAsync($"/Usuarios/Configurar2FA/{adminId}");
            Assert.Equal(HttpStatusCode.OK, configurar.StatusCode);
            var htmlConfigurar = await configurar.Content.ReadAsStringAsync();
            Assert.Contains("Activar el segundo factor", htmlConfigurar);

            var preparar = await client.PostAsync($"/Usuarios/Preparar2FA/{adminId}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = ExtraerTokenAntiforgery(htmlConfigurar)
                }));
            Assert.Equal(HttpStatusCode.Redirect, preparar.StatusCode);
            Assert.Equal($"/Usuarios/Confirmar2FA/{adminId}", preparar.Headers.Location?.OriginalString);

            var confirmar = await client.GetAsync($"/Usuarios/Confirmar2FA/{adminId}");
            Assert.Equal(HttpStatusCode.OK, confirmar.StatusCode);
            var htmlConfirmar = await confirmar.Content.ReadAsStringAsync();
            var secreto = ExtraerSecreto(htmlConfirmar);
            Assert.Equal(32, secreto.Length);

            var activar = await client.PostAsync($"/Usuarios/Confirmar2FA/{adminId}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = ExtraerTokenAntiforgery(htmlConfirmar),
                    ["Codigo"] = Totp.GenerarCodigoActual(secreto)
                }));
            Assert.Equal(HttpStatusCode.OK, activar.StatusCode);
            var htmlCodigos = await activar.Content.ReadAsStringAsync();
            Assert.Contains("Códigos de recuperación", htmlCodigos);
            var codigos = ExtraerCodigosDeRecuperacion(htmlCodigos);
            Assert.Equal(10, codigos.Count);

            _app.WithDb(ctx =>
            {
                var guardado = ctx.Usuarios.AsNoTracking().Single(u => u.UsuarioId == adminId);
                Assert.True(guardado.DosFactoresHabilitado);
                Assert.Equal(secreto, guardado.TotpSecret);

                var filas = ctx.CodigosRecuperacion.AsNoTracking()
                    .Where(c => c.UsuarioId == adminId)
                    .ToList();
                Assert.Equal(10, filas.Count);
                Assert.All(filas, f => Assert.False(f.Usado));

                // En la base solo quedan hashes, nunca los códigos en texto plano.
                var hashes = filas.Select(f => f.CodigoHash).ToHashSet();
                Assert.All(codigos, c => Assert.Contains(CodigoDeRecuperacion.Hashear(c), hashes));
                return true;
            });

            // El próximo login (otro cliente, sin headers de test) pide el código
            // y uno de los códigos mostrados en el alta lo completa.
            var segundo = _app.CreateAnonymousClient();
            Assert.Equal("/Accounts/DosFactores", (await LoginAsync(segundo, email, Clave)).Headers.Location?.OriginalString);
            var (_, tokenSegundo) = await AbrirChallengeAsync(segundo);
            var entrada = await EnviarCodigoAsync(segundo, tokenSegundo, codigos[0]);
            Assert.Equal(HttpStatusCode.Redirect, entrada.StatusCode);
            Assert.Equal("/admin", entrada.Headers.Location?.OriginalString);
        }

        [Fact]
        public async Task Configurar2FA_UsuarioComun_Forbidden()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx).UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var get = await client.GetAsync($"/Usuarios/Configurar2FA/{usuarioId}");
            Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);

            // Token de cualquier form de la app con la misma identidad: el rechazo
            // por rol debe salir 403, no un 400 de antiforgery.
            var paginaLogin = await client.GetAsync("/Accounts/Login");
            var preparar = await client.PostAsync($"/Usuarios/Preparar2FA/{usuarioId}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = ExtraerTokenAntiforgery(await paginaLogin.Content.ReadAsStringAsync())
                }));
            Assert.Equal(HttpStatusCode.Forbidden, preparar.StatusCode);
            Assert.False(_app.WithDb(ctx => ctx.Usuarios.AsNoTracking()
                .Single(u => u.UsuarioId == usuarioId).DosFactoresHabilitado));
        }
    }
}
