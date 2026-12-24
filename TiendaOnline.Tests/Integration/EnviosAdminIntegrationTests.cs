using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Panel de envíos (/admin/envios) contra la app real: el listado muestra el
    /// umbral de envío gratis vigente y el POST lo guarda en la fila de AppSettings
    /// (el service escribe real en SQLite) refrescando la caché de settings.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class EnviosAdminIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public EnviosAdminIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
        {
            var coincidencia = Regex.Match(
                html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
            Assert.True(coincidencia.Success, "El formulario no renderizó el token de antiforgery.");
            return coincidencia.Groups[1].Value;
        }

        private async Task<(HttpClient Client, string Token)> AdminEnListadoAsync(string email)
        {
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, email, Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var pagina = await client.GetAsync("/admin/envios/Listado");
            Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
            var token = ExtraerTokenAntiforgery(await pagina.Content.ReadAsStringAsync());
            return (client, token);
        }

        private string ValorUmbralEnBase()
            => _app.WithDb(ctx => ctx.AppSettings.AsNoTracking()
                .Single(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde).Value ?? string.Empty);

        [Fact]
        public async Task AdminEnvios_Listado_MuestraElUmbralVigenteYCamposDelPanel()
        {
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>()))
                .Returns("25000");
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "envios-admin-listado@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var response = await client.GetAsync("/admin/envios/Listado");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("gratis por monto", html);
            Assert.Contains("id=\"EnvioGratisDesde\"", html);
            Assert.Contains("value=\"25000\"", html);
            Assert.Contains("GuardarEnvioGratis", html);
        }

        [Fact]
        public async Task AdminEnvios_GuardarEnvioGratis_ActualizaLaFilaYRefrescaLaCache()
        {
            _app.ResetMocks();
            var (client, token) = await AdminEnListadoAsync("envios-admin-guardar@test.local");

            var response = await client.PostAsync("/admin/envios/GuardarEnvioGratis",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["EnvioGratisDesde"] = "50000.5"
                }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal("50000.5", ValorUmbralEnBase());
            _app.Settings.Verify(x => x.RefreshCache(), Times.Once);
        }

        [Fact]
        public async Task AdminEnvios_GuardarEnvioGratisNegativo_RechazaYNoTocaLaBase()
        {
            _app.ResetMocks();
            var valorPrevio = ValorUmbralEnBase();
            var (client, token) = await AdminEnListadoAsync("envios-admin-negativo@test.local");

            var response = await client.PostAsync("/admin/envios/GuardarEnvioGratis",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["EnvioGratisDesde"] = "-5"
                }));

            // Re-render con el error de validación (no redirect) y sin escribir.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("100.000.000", html);
            Assert.Equal(valorPrevio, ValorUmbralEnBase());
            _app.Settings.Verify(x => x.RefreshCache(), Times.Never);
        }

        [Fact]
        public async Task AdminEnvios_EditarZona_ConCostoDecimal_GuardaValorExacto()
        {
            // El input type="number" manda punto decimal (invariant). Con la cultura global
            // es-AR, el binder de decimal leería "800.5" como 8005: el POST parsea invariant
            // y acepta coma es-AR como fallback.
            _app.ResetMocks();
            var zonaId = _app.WithDb(ctx =>
                TestDatabase.SeedZonaEnvio(ctx, "Zona Decimal Test", costo: 500m).ZonaEnvioId);
            var (client, token) = await AdminEnListadoAsync("envios-admin-editar@test.local");

            var response = await client.PostAsync("/admin/envios/Editar",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["ZonaEnvioId"] = zonaId.ToString(),
                    ["Provincia"] = "Zona Decimal Test",
                    ["Costo"] = "800.5",
                    ["Activa"] = "true"
                }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var (costo, activa) = _app.WithDb(ctx =>
            {
                var zona = ctx.ZonasEnvio.AsNoTracking().Single(z => z.ZonaEnvioId == zonaId);
                return (zona.Costo, zona.Activa);
            });
            Assert.Equal(800.5m, costo);
            Assert.True(activa);

            // Fallback es-AR con coma decimal y toggle de zona deshabilitada (checkbox sin enviar).
            var conComa = await client.PostAsync("/admin/envios/Editar",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["ZonaEnvioId"] = zonaId.ToString(),
                    ["Provincia"] = "Zona Decimal Test",
                    ["Costo"] = "1200,75"
                }));

            Assert.Equal(HttpStatusCode.Found, conComa.StatusCode);
            var (costoComa, activaComa) = _app.WithDb(ctx =>
            {
                var zona = ctx.ZonasEnvio.AsNoTracking().Single(z => z.ZonaEnvioId == zonaId);
                return (zona.Costo, zona.Activa);
            });
            Assert.Equal(1200.75m, costoComa);
            Assert.False(activaComa);
        }

        [Fact]
        public async Task AdminEnvios_GuardarEnvioGratisSinToken_NoEscribe()
        {
            _app.ResetMocks();
            var valorPrevio = ValorUmbralEnBase();
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "envios-admin-sintoken@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var response = await client.PostAsync("/admin/envios/GuardarEnvioGratis",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["EnvioGratisDesde"] = "12345"
                }));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(valorPrevio, ValorUmbralEnBase());
        }

        [Fact]
        public async Task AdminEnvios_GuardarEnvioGratis_UsuarioComun_Prohibido()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "envios-usuario-comun@test.local").UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var response = await client.GetAsync("/admin/envios/Listado");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }
}
