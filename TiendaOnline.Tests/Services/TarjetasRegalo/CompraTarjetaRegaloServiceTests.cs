using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Compra online de gift cards: el monto sale del catálogo de denominaciones,
    /// la confirmación (MP o transferencia) emite las tarjetas, encola email y
    /// evento contable una sola vez y es idempotente ante reintentos.
    /// </summary>
    public class CompraTarjetaRegaloServiceTests
    {
        private static CrearCompraTarjetaRegaloDto CompraDto(
            int montoTarjetaRegaloId,
            int cantidad = 1,
            string nombre = "Ana",
            string email = "ana@test.local",
            string? mensaje = "Feliz día",
            MetodoPago metodoPago = MetodoPago.Transferencia)
            => new(montoTarjetaRegaloId, cantidad, nombre, email, mensaje, metodoPago);

        private static int JobsDeTarjetaRegalo()
            => JobStorage.Current.GetMonitoringApi()
                .EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarTarjetaRegaloAsync");

        // ------------------------------------------------------------------
        // Crear compra
        // ------------------------------------------------------------------

        [Fact]
        public async Task CrearCompra_Valido_TomaMontoDelCatalogoYCreaPendiente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx, email: "comprador@test.local");
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 25000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var pago = await sut.CrearCompraAsync(
                CompraDto(denominacion.MontoTarjetaRegaloId, cantidad: 3, nombre: "  Ana  ", email: " ana@test.local "),
                usuario.UsuarioId);

            Assert.Equal(25000m, pago.MontoUnitario);
            Assert.Equal(3, pago.Cantidad);
            Assert.Equal(75000m, pago.Total);
            Assert.Equal("comprador@test.local", pago.EmailUsuario);
            Assert.Equal("Test", pago.NombreUsuario);
            Assert.Equal("Tarjetas de regalo x3", pago.Descripcion);

            using var verify = db.CreateContext();
            var compra = await verify.ComprasTarjetaRegalo.AsNoTracking()
                .SingleAsync(c => c.CompraTarjetaRegaloId == pago.CompraTarjetaRegaloId);
            Assert.Equal(usuario.UsuarioId, compra.UsuarioId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente, compra.Estado);
            Assert.Equal(MetodoPago.Transferencia, compra.MetodoPago);
            Assert.Equal(75000m, compra.Total);
            Assert.Equal("Ana", compra.DestinatarioNombre);
            Assert.Equal("ana@test.local", compra.DestinatarioEmail);
            Assert.False(await verify.TarjetasRegalo.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearCompra_MensajeBlanco_SeGuardaNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var pago = await sut.CrearCompraAsync(
                CompraDto(denominacion.MontoTarjetaRegaloId, mensaje: "   "), usuario.UsuarioId);

            using var verify = db.CreateContext();
            Assert.Null((await verify.ComprasTarjetaRegalo.AsNoTracking()
                .FirstAsync(c => c.CompraTarjetaRegaloId == pago.CompraTarjetaRegaloId)).Mensaje);
        }

        [Fact]
        public async Task CrearCompra_DenominacionInactivaOInexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var inactiva = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m, activo: false);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(inactiva.MontoTarjetaRegaloId), usuario.UsuarioId));
            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(9999), usuario.UsuarioId));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(11)]
        public async Task CrearCompra_CantidadFueraDeRango_Lanza(int cantidad)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(denominacion.MontoTarjetaRegaloId, cantidad: cantidad), usuario.UsuarioId));
        }

        [Theory]
        [InlineData(MetodoPago.Efectivo)]
        [InlineData(MetodoPago.TarjetaRegalo)]
        public async Task CrearCompra_MetodoNoPermitido_Lanza(MetodoPago metodoPago)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(denominacion.MontoTarjetaRegaloId, metodoPago: metodoPago), usuario.UsuarioId));
        }

        [Fact]
        public async Task CrearCompra_DestinatarioInvalido_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(denominacion.MontoTarjetaRegaloId, nombre: "  "), usuario.UsuarioId));
            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(denominacion.MontoTarjetaRegaloId, email: "sin-arroba"), usuario.UsuarioId));
        }

        [Fact]
        public async Task CrearCompra_UsuarioInexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var denominacion = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearCompraAsync(CompraDto(denominacion.MontoTarjetaRegaloId), 9999));
        }

        // ------------------------------------------------------------------
        // Pago de la compra
        // ------------------------------------------------------------------

        [Fact]
        public async Task ObtenerParaPago_PropiaPendienteVigente_DevuelveDatos()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx, email: "u@test.local");
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 25000m, cantidad: 2);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var pago = await sut.ObtenerParaPagoAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId);

            Assert.NotNull(pago);
            Assert.Equal(50000m, pago!.Total);
            Assert.Equal("u@test.local", pago.EmailUsuario);
            Assert.Null(await sut.ObtenerParaPagoAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId + 1));
        }

        [Fact]
        public async Task ObtenerParaPago_NoPendienteOVencida_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var pagada = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, estado: EstadoCompraTarjetaRegalo.Pagada);
            var vencida = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, fechaCompra: DateTime.Now.AddHours(-25));
            var sut = Sut.CompraTarjetaRegalo(ctx);

            Assert.Null(await sut.ObtenerParaPagoAsync(pagada.CompraTarjetaRegaloId, usuario.UsuarioId));
            Assert.Null(await sut.ObtenerParaPagoAsync(vencida.CompraTarjetaRegaloId, usuario.UsuarioId));
        }

        [Fact]
        public async Task ConfirmarPago_Valido_EmiteTarjetasMovimientosEventoYEmail()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx, email: "comprador@test.local");
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 25000m, cantidad: 3,
                metodoPago: MetodoPago.MercadoPago, mensaje: "Para vos",
                destinatarioNombre: "Ana", destinatarioEmail: "ana@test.local");
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, It.IsAny<string>())).Returns("365");
            var sut = Sut.CompraTarjetaRegalo(ctx, settings.Object);
            var jobsAntes = JobsDeTarjetaRegalo();

            var confirmado = await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, 75000m, "tx-mp-1");

            Assert.True(confirmado);
            Assert.Equal(jobsAntes + 1, JobsDeTarjetaRegalo());

            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking()
                .SingleAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pagada, compraDb.Estado);
            Assert.NotNull(compraDb.FechaPago);
            Assert.Equal("tx-mp-1", compraDb.TransaccionPagoId);

            var tarjetas = await verify.TarjetasRegalo.AsNoTracking()
                .Where(t => t.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .ToListAsync();
            Assert.Equal(3, tarjetas.Count);
            Assert.Equal(3, tarjetas.Select(t => t.Codigo).Distinct().Count());
            Assert.All(tarjetas, t =>
            {
                Assert.Equal(25000m, t.MontoInicial);
                Assert.Equal(25000m, t.Saldo);
                Assert.Equal(EstadoTarjetaRegalo.Activa, t.Estado);
                Assert.Equal(OrigenTarjetaRegalo.Compra, t.Origen);
                Assert.Equal(usuario.UsuarioId, t.CompradorUsuarioId);
                Assert.Equal("Para vos", t.Mensaje);
                Assert.Equal("Ana", t.DestinatarioNombre);
                Assert.Equal("ana@test.local", t.DestinatarioEmail);
                Assert.Equal(DateTime.Now.Date.AddDays(365), t.FechaVencimiento);
            });

            var movimientos = await verify.MovimientosTarjetaRegalo.AsNoTracking().ToListAsync();
            Assert.Equal(3, movimientos.Count);
            Assert.All(movimientos, m =>
            {
                Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, m.Tipo);
                Assert.Equal(25000m, m.Monto);
                Assert.Equal(25000m, m.SaldoResultante);
            });

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.TarjetaRegaloEmitida, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(compra.CompraTarjetaRegaloId, raiz.GetProperty("compraTarjetaRegaloId").GetInt32());
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("tarjetaRegaloId").ValueKind);
            Assert.Equal(75000m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal("MercadoPago", raiz.GetProperty("metodoPago").GetString());
            Assert.False(raiz.GetProperty("cortesia").GetBoolean());
        }

        [Fact]
        public async Task ConfirmarPago_DiasVigenciaCero_TarjetasSinVencimiento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 10000m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TarjetasRegaloDiasVigencia, It.IsAny<string>())).Returns("0");
            var sut = Sut.CompraTarjetaRegalo(ctx, settings.Object);

            Assert.True(await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, 10000m, "tx-1"));

            using var verify = db.CreateContext();
            var tarjeta = await verify.TarjetasRegalo.AsNoTracking().SingleAsync();
            Assert.Null(tarjeta.FechaVencimiento);
        }

        [Fact]
        public async Task ConfirmarPago_YaPagada_EsIdempotenteYNoDuplicaNada()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 10000m, cantidad: 2);
            var sut = Sut.CompraTarjetaRegalo(ctx);
            var jobsAntes = JobsDeTarjetaRegalo();

            Assert.True(await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, 20000m, "tx-1"));
            var jobsTrasPrimera = JobsDeTarjetaRegalo();
            Assert.True(await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, 20000m, "tx-1"));

            Assert.Equal(jobsAntes + 1, jobsTrasPrimera);
            Assert.Equal(jobsTrasPrimera, JobsDeTarjetaRegalo());
            using var verify = db.CreateContext();
            Assert.Equal(2, await verify.TarjetasRegalo.CountAsync());
            Assert.Equal(2, await verify.MovimientosTarjetaRegalo.CountAsync());
            Assert.Equal(1, await verify.EventosOutbox.CountAsync());
        }

        [Fact]
        public async Task ConfirmarPago_MontoNoCoincide_DevuelveFalseSinEmitir()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 10000m, cantidad: 2);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var confirmado = await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, 15000m, "tx-1");

            Assert.False(confirmado);
            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente, compraDb.Estado);
            Assert.False(await verify.TarjetasRegalo.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task ConfirmarPago_Inexistente_DevuelveFalse()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CompraTarjetaRegalo(ctx);

            Assert.False(await sut.ConfirmarPagoAsync(9999, 10000m, "tx-1"));
        }

        [Fact]
        public async Task ConfirmarPago_Vencida_MarcaVencidaYDevuelveFalse()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, fechaCompra: DateTime.Now.AddHours(-25));
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var confirmado = await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, compra.Total, "tx-1");

            Assert.False(confirmado);
            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Vencida, compraDb.Estado);
            Assert.False(await verify.TarjetasRegalo.AnyAsync());
        }

        [Theory]
        [InlineData(EstadoCompraTarjetaRegalo.Rechazada)]
        [InlineData(EstadoCompraTarjetaRegalo.Vencida)]
        public async Task ConfirmarPago_EstadoNoPendiente_DevuelveFalse(EstadoCompraTarjetaRegalo estado)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, estado: estado);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            Assert.False(await sut.ConfirmarPagoAsync(compra.CompraTarjetaRegaloId, compra.Total, "tx-1"));
            using var verify = db.CreateContext();
            Assert.False(await verify.TarjetasRegalo.AnyAsync());
        }

        // ------------------------------------------------------------------
        // Transferencia: comprobante, aprobación y rechazo
        // ------------------------------------------------------------------

        [Fact]
        public async Task AdjuntarComprobante_PropiaPendienteTransferencia_GuardaUrlYFecha()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await sut.AdjuntarComprobanteAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId, "https://res.cloudinary.com/x/comprobante.jpg");

            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal("https://res.cloudinary.com/x/comprobante.jpg", compraDb.ComprobanteUrl);
            Assert.NotNull(compraDb.FechaComprobante);
        }

        [Fact]
        public async Task AdjuntarComprobante_Ajena_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AdjuntarComprobanteAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId + 1, "https://x/y.jpg"));
        }

        [Theory]
        [InlineData(MetodoPago.MercadoPago, EstadoCompraTarjetaRegalo.Pendiente)]
        [InlineData(MetodoPago.Transferencia, EstadoCompraTarjetaRegalo.Pagada)]
        public async Task AdjuntarComprobante_MetodoOMetodoNoPendiente_Lanza(MetodoPago metodoPago, EstadoCompraTarjetaRegalo estado)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: metodoPago, estado: estado);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AdjuntarComprobanteAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId, "https://x/y.jpg"));
        }

        [Fact]
        public async Task AprobarTransferencia_SinComprobante_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AprobarTransferenciaAsync(compra.CompraTarjetaRegaloId));
        }

        [Fact]
        public async Task AprobarTransferencia_ConComprobante_EmiteTarjetasYConfirmaCompra()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 10000m, cantidad: 2,
                metodoPago: MetodoPago.Transferencia,
                comprobanteUrl: "https://res.cloudinary.com/x/comprobante.jpg");
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var aprobado = await sut.AprobarTransferenciaAsync(compra.CompraTarjetaRegaloId);

            Assert.True(aprobado);
            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pagada, compraDb.Estado);
            Assert.Equal(2, await verify.TarjetasRegalo.CountAsync());
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.TarjetaRegaloEmitida, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            Assert.Equal("Transferencia", payload.RootElement.GetProperty("metodoPago").GetString());
        }

        [Fact]
        public async Task AprobarTransferencia_NoTransferencia_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.MercadoPago,
                comprobanteUrl: "https://x/y.jpg");
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AprobarTransferenciaAsync(compra.CompraTarjetaRegaloId));
        }

        [Fact]
        public async Task AprobarTransferencia_NoPendiente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, estado: EstadoCompraTarjetaRegalo.Pagada,
                metodoPago: MetodoPago.Transferencia, comprobanteUrl: "https://x/y.jpg");
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.AprobarTransferenciaAsync(compra.CompraTarjetaRegaloId));
        }

        [Fact]
        public async Task AprobarTransferencia_Inexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(() => sut.AprobarTransferenciaAsync(9999));
        }

        [Fact]
        public async Task RechazarTransferencia_PendienteTransferencia_MarcaRechazadaYBorraComprobante()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            const string url = "https://res.cloudinary.com/demo/Comprobantes/GiftCard-Compra-000001.pdf";
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia,
                comprobanteUrl: url);
            var imagen = new Mock<IImagenService>();
            imagen.Setup(x => x.ExtraerPublicIdDesdeUrl(url)).Returns("Comprobantes/giftcard-pub-1");
            var sut = Sut.CompraTarjetaRegalo(ctx, imagen: imagen);

            await sut.RechazarTransferenciaAsync(compra.CompraTarjetaRegaloId, "Comprobante ilegible");

            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Rechazada, compraDb.Estado);
            Assert.False(await verify.TarjetasRegalo.AnyAsync());
            imagen.Verify(x => x.BorrarImagenAsync("Comprobantes/giftcard-pub-1", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RechazarTransferencia_FallaBorradoCloudinary_QuedaRechazadaIgual()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            const string url = "https://res.cloudinary.com/demo/Comprobantes/GiftCard-Compra-000002.pdf";
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia,
                comprobanteUrl: url);
            var imagen = new Mock<IImagenService>();
            imagen.Setup(x => x.ExtraerPublicIdDesdeUrl(url)).Returns("Comprobantes/giftcard-pub-2");
            imagen.Setup(x => x.BorrarImagenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Cloudinary caído"));
            var sut = Sut.CompraTarjetaRegalo(ctx, imagen: imagen);

            await sut.RechazarTransferenciaAsync(compra.CompraTarjetaRegaloId, "Comprobante ilegible");

            using var verify = db.CreateContext();
            var compraDb = await verify.ComprasTarjetaRegalo.AsNoTracking()
                .FirstAsync(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId);
            Assert.Equal(EstadoCompraTarjetaRegalo.Rechazada, compraDb.Estado);
        }

        [Theory]
        [InlineData(MetodoPago.MercadoPago, EstadoCompraTarjetaRegalo.Pendiente)]
        [InlineData(MetodoPago.Transferencia, EstadoCompraTarjetaRegalo.Pagada)]
        public async Task RechazarTransferencia_EstadoOMetodoInvalido_Lanza(MetodoPago metodoPago, EstadoCompraTarjetaRegalo estado)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: metodoPago, estado: estado);
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.RechazarTransferenciaAsync(compra.CompraTarjetaRegaloId, "motivo"));
        }

        [Fact]
        public async Task RechazarTransferencia_Inexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CompraTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.RechazarTransferenciaAsync(9999, "motivo"));
        }

        [Fact]
        public async Task CancelarVencidas_SoloPendientesDeMasDe24h()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var vencida = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, fechaCompra: DateTime.Now.AddHours(-25));
            var reciente = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, fechaCompra: DateTime.Now.AddHours(-2));
            var pagadaVieja = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, estado: EstadoCompraTarjetaRegalo.Pagada,
                fechaCompra: DateTime.Now.AddHours(-48));
            var sut = Sut.CompraTarjetaRegalo(ctx);

            var canceladas = await sut.CancelarVencidasAsync();

            Assert.Equal(1, canceladas);
            using var verify = db.CreateContext();
            Assert.Equal(EstadoCompraTarjetaRegalo.Vencida,
                (await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == vencida.CompraTarjetaRegaloId)).Estado);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente,
                (await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == reciente.CompraTarjetaRegaloId)).Estado);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pagada,
                (await verify.ComprasTarjetaRegalo.AsNoTracking().FirstAsync(c => c.CompraTarjetaRegaloId == pagadaVieja.CompraTarjetaRegaloId)).Estado);
        }
    }
}
