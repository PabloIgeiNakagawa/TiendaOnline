using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Emisión manual/cortesía, anulación, vencimiento, canje con claim
    /// condicional y reversión (incluida la tarjeta anulada que renace).
    /// </summary>
    public class TarjetaRegaloCommandServiceTests
    {
        private static EmisionManualTarjetaRegaloDto Emision(
            decimal monto = 50000m,
            string nombre = "Juana",
            string email = "juana@test.local",
            string? mensaje = "Feliz cumple",
            DateTime? vencimiento = null)
            => new(monto, nombre, email, mensaje, vencimiento);

        private static int JobsDeTarjetaRegalo()
            => JobStorage.Current.GetMonitoringApi()
                .EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarTarjetaRegaloAsync");

        private static int SembrarPedido(TiendaContext ctx)
        {
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            return TestDatabase.SeedPedido(ctx, usuario, producto, 1).PedidoId;
        }

        [Fact]
        public async Task EmitirManual_Valido_CreaTarjetaMovimientoEventoYEmail()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, It.IsAny<string>())).Returns("365");
            var sut = Sut.TarjetaRegaloCommand(ctx, settings.Object);
            var jobsAntes = JobsDeTarjetaRegalo();

            var dto = await sut.EmitirManualAsync(Emision());

            using var verify = db.CreateContext();
            var tarjeta = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == dto.TarjetaRegaloId);
            Assert.Equal("TS-", tarjeta.Codigo[..3]);
            Assert.Equal(50000m, tarjeta.MontoInicial);
            Assert.Equal(50000m, tarjeta.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjeta.Estado);
            Assert.Equal(OrigenTarjetaRegalo.Manual, tarjeta.Origen);
            Assert.Null(tarjeta.CompradorUsuarioId);
            Assert.Equal("Juana", tarjeta.DestinatarioNombre);
            Assert.Equal("juana@test.local", tarjeta.DestinatarioEmail);
            Assert.Equal("Feliz cumple", tarjeta.Mensaje);
            // Vencimiento configurable: hoy + 365 días (fecha calendario).
            Assert.Equal(DateTime.Now.Date.AddDays(365), tarjeta.FechaVencimiento);

            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking()
                .SingleAsync(m => m.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, movimiento.Tipo);
            Assert.Equal(50000m, movimiento.Monto);
            Assert.Equal(50000m, movimiento.SaldoResultante);

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.TarjetaRegaloEmitida, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(tarjeta.TarjetaRegaloId, raiz.GetProperty("tarjetaRegaloId").GetInt32());
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("compraTarjetaRegaloId").ValueKind);
            Assert.Equal(50000m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(EventosTesoreria.MetodoCortesia, raiz.GetProperty("metodoPago").GetString());
            Assert.True(raiz.GetProperty("cortesia").GetBoolean());

            Assert.Equal(jobsAntes + 1, JobsDeTarjetaRegalo());
        }

        [Fact]
        public async Task EmitirManual_DiasVigenciaCero_SinVencimiento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, It.IsAny<string>())).Returns("0");
            var sut = Sut.TarjetaRegaloCommand(ctx, settings.Object);

            var dto = await sut.EmitirManualAsync(Emision(vencimiento: null));

            using var verify = db.CreateContext();
            var tarjeta = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == dto.TarjetaRegaloId);
            Assert.Null(tarjeta.FechaVencimiento);
        }

        [Fact]
        public async Task EmitirManual_ValorNoNumericoDeVigencia_SinVencimiento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, It.IsAny<string>())).Returns("abc");
            var sut = Sut.TarjetaRegaloCommand(ctx, settings.Object);

            var dto = await sut.EmitirManualAsync(Emision(vencimiento: null));

            using var verify = db.CreateContext();
            var tarjeta = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == dto.TarjetaRegaloId);
            Assert.Null(tarjeta.FechaVencimiento);
        }

        [Fact]
        public async Task EmitirManual_FechaVencimientoExplicitaSeRespeta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var vencimiento = DateTime.Now.AddDays(30);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            var dto = await sut.EmitirManualAsync(Emision(vencimiento: vencimiento));

            Assert.Equal(vencimiento, dto.FechaVencimiento);
        }

        [Fact]
        public async Task EmitirManual_FechaVencimientoPasada_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.EmitirManualAsync(Emision(vencimiento: DateTime.Now.AddMinutes(-1))));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-10)]
        [InlineData(10.555)]
        public async Task EmitirManual_MontoInvalido_Lanza(decimal monto)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(() => sut.EmitirManualAsync(Emision(monto: monto)));
        }

        [Fact]
        public async Task EmitirManual_NombreVacio_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.EmitirManualAsync(Emision(nombre: "   ")));
        }

        [Fact]
        public async Task EmitirManual_EmailInvalido_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.EmitirManualAsync(Emision(email: "sin-arroba")));
        }

        [Fact]
        public async Task Anular_SaldoCompleto_MarcaAnuladaYDejaMovimientoYEvento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await sut.AnularAsync(tarjeta.TarjetaRegaloId);

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(EstadoTarjetaRegalo.Anulada, tarjetaDb.Estado);
            Assert.Equal(0m, tarjetaDb.Saldo);

            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Anulacion, movimiento.Tipo);
            Assert.Equal(50000m, movimiento.Monto);
            Assert.Equal(0m, movimiento.SaldoResultante);

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.TarjetaRegaloAnulada, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            Assert.Equal(tarjeta.TarjetaRegaloId, payload.RootElement.GetProperty("tarjetaRegaloId").GetInt32());
            Assert.Equal(50000m, payload.RootElement.GetProperty("monto").GetDecimal());
        }

        [Fact]
        public async Task Anular_SaldoParcial_LanzaYNoTocaNada()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 20000m);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(() => sut.AnularAsync(tarjeta.TarjetaRegaloId));

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);
            Assert.Equal(20000m, tarjetaDb.Saldo);
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task Anular_Inexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(() => sut.AnularAsync(9999));
        }

        [Fact]
        public async Task Anular_YaAnulada_NoDuplicaEventoNiMovimiento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Anulada);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await sut.AnularAsync(tarjeta.TarjetaRegaloId);

            using var verify = db.CreateContext();
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task Anular_AgotadaConSaldoCero_AnulaSinEventoNiMovimiento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Agotada);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await sut.AnularAsync(tarjeta.TarjetaRegaloId);

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(EstadoTarjetaRegalo.Anulada, tarjetaDb.Estado);
            Assert.Equal(0m, tarjetaDb.Saldo);
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task MarcarVencidas_MarcaSoloActivasConSaldoYFechaPasada()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var vencida = TestDatabase.SeedTarjetaRegalo(ctx, fechaVencimiento: DateTime.Now.AddMinutes(-1));
            var vigente = TestDatabase.SeedTarjetaRegalo(ctx, fechaVencimiento: DateTime.Now.AddDays(1));
            var sinVencimiento = TestDatabase.SeedTarjetaRegalo(ctx, fechaVencimiento: null);
            var agotadaVieja = TestDatabase.SeedTarjetaRegalo(ctx, saldo: 0m, estado: EstadoTarjetaRegalo.Agotada,
                fechaVencimiento: DateTime.Now.AddDays(-5));
            var sut = Sut.TarjetaRegaloCommand(ctx);

            var filas = await sut.MarcarVencidasAsync();

            Assert.Equal(1, filas);
            using var verify = db.CreateContext();
            Assert.Equal(EstadoTarjetaRegalo.Vencida,
                (await verify.TarjetasRegalo.AsNoTracking().FirstAsync(t => t.TarjetaRegaloId == vencida.TarjetaRegaloId)).Estado);
            Assert.Equal(EstadoTarjetaRegalo.Activa,
                (await verify.TarjetasRegalo.AsNoTracking().FirstAsync(t => t.TarjetaRegaloId == vigente.TarjetaRegaloId)).Estado);
            Assert.Equal(EstadoTarjetaRegalo.Activa,
                (await verify.TarjetasRegalo.AsNoTracking().FirstAsync(t => t.TarjetaRegaloId == sinVencimiento.TarjetaRegaloId)).Estado);
            Assert.Equal(EstadoTarjetaRegalo.Agotada,
                (await verify.TarjetasRegalo.AsNoTracking().FirstAsync(t => t.TarjetaRegaloId == agotadaVieja.TarjetaRegaloId)).Estado);
        }

        [Fact]
        public async Task AplicarCanje_Parcial_RestaSaldoYMantieneActiva()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m);
            var pedidoId = SembrarPedido(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await sut.AplicarCanjeAsync(tarjeta.TarjetaRegaloId, pedidoId, 15000m);

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(35000m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);

            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Canje, movimiento.Tipo);
            Assert.Equal(15000m, movimiento.Monto);
            Assert.Equal(35000m, movimiento.SaldoResultante);
            Assert.Equal(pedidoId, movimiento.PedidoId);
        }

        [Fact]
        public async Task AplicarCanje_SaldoExacto_MarcaAgotadaYSaldoCero()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m);
            var pedidoId = SembrarPedido(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await sut.AplicarCanjeAsync(tarjeta.TarjetaRegaloId, pedidoId, 50000m);

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(0m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Agotada, tarjetaDb.Estado);
        }

        [Fact]
        public async Task AplicarCanje_SaldoInsuficiente_LanzaYNoTocaSaldo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoDisponibleException>(
                () => sut.AplicarCanjeAsync(tarjeta.TarjetaRegaloId, 10, 15000m));

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(10000m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
        }

        [Fact]
        public async Task AplicarCanje_FechaVencida_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m,
                fechaVencimiento: DateTime.Now.AddMinutes(-1));
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoDisponibleException>(
                () => sut.AplicarCanjeAsync(tarjeta.TarjetaRegaloId, 10, 10000m));
        }

        [Fact]
        public async Task AplicarCanje_MontoNoPositivo_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AplicarCanjeAsync(tarjeta.TarjetaRegaloId, 10, 0m));
        }

        [Fact]
        public async Task RevertirCanje_TarjetaAgotada_SumaSaldoReactivaYRegistraReversion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Agotada);
            var pedidoId = SembrarPedido(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            var repuesta = await sut.RevertirCanjeAsync(tarjeta.TarjetaRegaloId, pedidoId, 20000m);

            Assert.Null(repuesta);
            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(20000m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);

            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Reversion, movimiento.Tipo);
            Assert.Equal(20000m, movimiento.Monto);
            Assert.Equal(20000m, movimiento.SaldoResultante);
            Assert.Equal(pedidoId, movimiento.PedidoId);
        }

        [Fact]
        public async Task RevertirCanje_ActivaConSaldo_SumaSaldoYRegistraReversion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 30000m);
            var pedidoId = SembrarPedido(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            var repuesta = await sut.RevertirCanjeAsync(tarjeta.TarjetaRegaloId, pedidoId, 15000m);

            Assert.Null(repuesta);
            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(45000m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);
            Assert.Single(await verify.MovimientosTarjetaRegalo.AsNoTracking().ToListAsync());
        }

        [Fact]
        public async Task RevertirCanje_TarjetaAnulada_CreaNuevaConMismosDatosYDevuelveDto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var comprador = TestDatabase.SeedUsuario(ctx, email: "comprador@test.local");
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, comprador, estado: EstadoCompraTarjetaRegalo.Pagada);
            var original = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Anulada, origen: OrigenTarjetaRegalo.Compra,
                comprador: comprador, compra: compra,
                fechaVencimiento: DateTime.Now.AddDays(100), mensaje: "Para vos",
                destinatarioNombre: "Destino", destinatarioEmail: "destino@test.local");
            var pedidoId = SembrarPedido(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            var repuesta = await sut.RevertirCanjeAsync(original.TarjetaRegaloId, pedidoId, 30000m);

            Assert.NotNull(repuesta);
            Assert.NotEqual(original.TarjetaRegaloId, repuesta.TarjetaRegaloId);
            Assert.Equal(30000m, repuesta.MontoInicial);
            Assert.Equal(30000m, repuesta.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, repuesta.Estado);
            Assert.Equal(OrigenTarjetaRegalo.Compra, repuesta.Origen);
            Assert.Equal(comprador.UsuarioId, repuesta.CompradorUsuarioId);
            Assert.Equal(compra.CompraTarjetaRegaloId, repuesta.CompraTarjetaRegaloId);
            Assert.Equal("Destino", repuesta.DestinatarioNombre);
            Assert.Equal("destino@test.local", repuesta.DestinatarioEmail);
            Assert.Equal("Para vos", repuesta.Mensaje);
            Assert.Equal(original.FechaVencimiento, repuesta.FechaVencimiento);
            Assert.NotEqual(original.Codigo, repuesta.Codigo);

            using var verify = db.CreateContext();
            var nueva = await verify.TarjetasRegalo.AsNoTracking().SingleAsync(t => t.TarjetaRegaloId == repuesta.TarjetaRegaloId);
            Assert.Equal(30000m, nueva.Saldo);
            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking()
                .SingleAsync(m => m.TarjetaRegaloId == nueva.TarjetaRegaloId);
            Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, movimiento.Tipo);
            Assert.Equal(30000m, movimiento.Monto);
            Assert.Equal(pedidoId, movimiento.PedidoId);
        }

        [Fact]
        public async Task RevertirCanje_MontoNoPositivo_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx);
            var sut = Sut.TarjetaRegaloCommand(ctx);

            Assert.Null(await sut.RevertirCanjeAsync(tarjeta.TarjetaRegaloId, 10, 0m));
            Assert.Null(await sut.RevertirCanjeAsync(tarjeta.TarjetaRegaloId, 10, -5m));

            using var verify = db.CreateContext();
            Assert.Equal(10000m, (await verify.TarjetasRegalo.AsNoTracking().FirstAsync()).Saldo);
        }

        [Fact]
        public async Task RevertirCanje_TarjetaInexistente_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloCommand(ctx);

            Assert.Null(await sut.RevertirCanjeAsync(9999, 10, 5000m));
        }
    }
}
