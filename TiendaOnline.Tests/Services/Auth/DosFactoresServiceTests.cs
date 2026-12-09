using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Seguridad;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Auth;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Auth
{
    /// <summary>
    /// Alta y verificación del segundo factor del panel: el secreto se confirma
    /// con un código antes de habilitarse, los códigos de recuperación quedan
    /// hasheados y de un solo uso, y la desactivación exige la contraseña actual.
    /// </summary>
    public class DosFactoresServiceTests
    {
        private static DosFactoresService Sut(TiendaContext ctx)
            => new(ctx, new PasswordHasher<Usuario>());

        private static async Task<(Usuario usuario, ConfiguracionDosFactoresDto configuracion)> PrepararUsuarioConConfig(
            TiendaContext ctx)
        {
            var usuario = TestDatabase.SeedUsuario(ctx);
            var sut = Sut(ctx);
            var configuracion = await sut.GenerarConfiguracionAsync(usuario.UsuarioId);
            return (usuario, configuracion);
        }

        [Fact]
        public async Task GenerarConfiguracion_UsuarioActivo_DevuelveSecretoYUriDelEmail()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx, email: "admin2fa@test.local");
            var sut = Sut(ctx);

            var configuracion = await sut.GenerarConfiguracionAsync(usuario.UsuarioId);

            Assert.Equal(32, configuracion.Secreto.Length);
            Assert.Contains($"secret={configuracion.Secreto}", configuracion.OtpauthUri);
            Assert.Contains(Uri.EscapeDataString("admin2fa@test.local"), configuracion.OtpauthUri);

            // Todavía no se guardó nada: el alta recién se confirma con un código.
            var guardado = await ctx.Usuarios.AsNoTracking().FirstAsync(u => u.UsuarioId == usuario.UsuarioId);
            Assert.False(guardado.DosFactoresHabilitado);
            Assert.Null(guardado.TotpSecret);
        }

        [Fact]
        public async Task GenerarConfiguracion_UsuarioInexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await Assert.ThrowsAsync<UsuarioNoEncontradoException>(
                () => Sut(ctx).GenerarConfiguracionAsync(999));
        }

        [Fact]
        public async Task ConfirmarActivacion_CodigoValido_HabilitaYDevuelveDiezCodigosHasheados()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var (usuario, configuracion) = await PrepararUsuarioConConfig(ctx);
            var sut = Sut(ctx);
            var codigo = Totp.GenerarCodigoActual(configuracion.Secreto);

            var codigos = await sut.ConfirmarActivacionAsync(usuario.UsuarioId, configuracion.Secreto, codigo);

            Assert.Equal(10, codigos.Count);
            Assert.Equal(10, codigos.Distinct().Count());
            Assert.All(codigos, c => Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", c));

            await using var verificacion = db.CreateContext();
            var guardado = await verificacion.Usuarios.AsNoTracking().FirstAsync(u => u.UsuarioId == usuario.UsuarioId);
            Assert.True(guardado.DosFactoresHabilitado);
            Assert.Equal(configuracion.Secreto, guardado.TotpSecret);

            var filas = await verificacion.CodigosRecuperacion
                .Where(c => c.UsuarioId == usuario.UsuarioId)
                .ToListAsync();
            Assert.Equal(10, filas.Count);
            var hashesGuardados = filas.Select(f => f.CodigoHash).ToHashSet();
            Assert.All(codigos, c => Assert.Contains(CodigoDeRecuperacion.Hashear(c), hashesGuardados));
            Assert.All(filas, f => Assert.False(f.Usado));
        }

        [Fact]
        public async Task ConfirmarActivacion_NoAuditaElSecreto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var (usuario, configuracion) = await PrepararUsuarioConConfig(ctx);
            var codigo = Totp.GenerarCodigoActual(configuracion.Secreto);

            await Sut(ctx).ConfirmarActivacionAsync(usuario.UsuarioId, configuracion.Secreto, codigo);

            var auditoria = await ctx.Auditorias
                .Where(a => a.TablaAfectada == nameof(Usuario))
                .OrderByDescending(a => a.AuditoriaId)
                .FirstAsync();
            Assert.DoesNotContain(configuracion.Secreto, auditoria.DatosNuevos);
            Assert.DoesNotContain(nameof(Usuario.TotpSecret), auditoria.DatosNuevos);
            Assert.Contains(nameof(Usuario.DosFactoresHabilitado), auditoria.DatosNuevos);
        }

        [Fact]
        public async Task ConfirmarActivacion_CodigoInvalido_LanzaYNoHabilita()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var (usuario, configuracion) = await PrepararUsuarioConConfig(ctx);

            await Assert.ThrowsAsync<CodigoDosFactoresInvalidoException>(
                () => Sut(ctx).ConfirmarActivacionAsync(usuario.UsuarioId, configuracion.Secreto, "000000"));

            var guardado = await ctx.Usuarios.AsNoTracking().FirstAsync(u => u.UsuarioId == usuario.UsuarioId);
            Assert.False(guardado.DosFactoresHabilitado);
        }

        [Fact]
        public async Task ValidarCodigo_TotpDelPeriodoActual_True()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var (usuario, configuracion) = await PrepararUsuarioConConfig(ctx);
            var sut = Sut(ctx);
            await sut.ConfirmarActivacionAsync(
                usuario.UsuarioId, configuracion.Secreto, Totp.GenerarCodigoActual(configuracion.Secreto));

            var valido = await sut.ValidarCodigoAsync(
                usuario.UsuarioId, Totp.GenerarCodigoActual(configuracion.Secreto));

            Assert.True(valido);
        }

        [Fact]
        public async Task ValidarCodigo_CodigoDeRecuperacion_SirveUnaSolaVez()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var (usuario, configuracion) = await PrepararUsuarioConConfig(ctx);
            var sut = Sut(ctx);
            var codigos = await sut.ConfirmarActivacionAsync(
                usuario.UsuarioId, configuracion.Secreto, Totp.GenerarCodigoActual(configuracion.Secreto));

            Assert.True(await sut.ValidarCodigoAsync(usuario.UsuarioId, codigos[0]));
            Assert.False(await sut.ValidarCodigoAsync(usuario.UsuarioId, codigos[0]));

            var fila = await ctx.CodigosRecuperacion
                .AsNoTracking()
                .FirstAsync(c => c.CodigoHash == CodigoDeRecuperacion.Hashear(codigos[0]));
            Assert.True(fila.Usado);
            Assert.NotNull(fila.FechaUso);
        }

        [Fact]
        public async Task ValidarCodigo_SinDosFactores_False()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);

            Assert.False(await Sut(ctx).ValidarCodigoAsync(usuario.UsuarioId, "123456"));
        }

        [Fact]
        public async Task Desactivar_PasswordCorrecta_BorraSecretoYCodigos()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var hasher = new PasswordHasher<Usuario>();
            usuario.Contrasena = hasher.HashPassword(usuario, "Clave123!");
            await ctx.SaveChangesAsync();

            var sut = Sut(ctx);
            var configuracion = await sut.GenerarConfiguracionAsync(usuario.UsuarioId);
            await sut.ConfirmarActivacionAsync(
                usuario.UsuarioId, configuracion.Secreto, Totp.GenerarCodigoActual(configuracion.Secreto));

            await sut.DesactivarAsync(usuario.UsuarioId, "Clave123!");

            var guardado = await ctx.Usuarios.AsNoTracking().FirstAsync(u => u.UsuarioId == usuario.UsuarioId);
            Assert.False(guardado.DosFactoresHabilitado);
            Assert.Null(guardado.TotpSecret);
            Assert.Empty(await ctx.CodigosRecuperacion.Where(c => c.UsuarioId == usuario.UsuarioId).ToListAsync());
        }

        [Fact]
        public async Task Desactivar_PasswordIncorrecta_LanzaYConservaElAlta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var hasher = new PasswordHasher<Usuario>();
            usuario.Contrasena = hasher.HashPassword(usuario, "Clave123!");
            await ctx.SaveChangesAsync();

            var sut = Sut(ctx);
            var configuracion = await sut.GenerarConfiguracionAsync(usuario.UsuarioId);
            await sut.ConfirmarActivacionAsync(
                usuario.UsuarioId, configuracion.Secreto, Totp.GenerarCodigoActual(configuracion.Secreto));

            await Assert.ThrowsAsync<PasswordActualIncorrectaException>(
                () => sut.DesactivarAsync(usuario.UsuarioId, "OtraClave!"));

            var guardado = await ctx.Usuarios.AsNoTracking().FirstAsync(u => u.UsuarioId == usuario.UsuarioId);
            Assert.True(guardado.DosFactoresHabilitado);
            Assert.Equal(10, await ctx.CodigosRecuperacion.CountAsync(c => c.UsuarioId == usuario.UsuarioId));
        }
    }
}
