using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Consultas de compras de gift cards: instrucciones de transferencia con
    /// ownership, listado del usuario y listado admin con filtro por estado.
    /// </summary>
    public class CompraTarjetaRegaloQueryServiceTests
    {
        private static Mock<IAppSettingsService> Settings()
        {
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.TransferenciaCbu)).Returns("0000000000000000000001");
            settings.Setup(x => x.GetValue(AppSettingsKeys.TransferenciaAlias)).Returns("tienda.test");
            settings.Setup(x => x.GetValue(AppSettingsKeys.TransferenciaTitular)).Returns("Tienda Test");
            return settings;
        }

        [Fact]
        public async Task ObtenerInstrucciones_PropiaTransferencia_DevuelveCbuAliasTitularYTotal()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 10000m, cantidad: 2,
                metodoPago: MetodoPago.Transferencia);
            var sut = Sut.CompraTarjetaRegaloQuery(ctx, Settings().Object);

            var instrucciones = await sut.ObtenerInstruccionesAsync(compra.CompraTarjetaRegaloId, usuario.UsuarioId);

            Assert.NotNull(instrucciones);
            Assert.Equal(20000m, instrucciones!.Total);
            Assert.Equal("0000000000000000000001", instrucciones.Cbu);
            Assert.Equal("tienda.test", instrucciones.Alias);
            Assert.Equal("Tienda Test", instrucciones.Titular);
            // La URL de comprobante no viaja en las instrucciones.
            Assert.DoesNotContain("https://", instrucciones.ToString()!);
        }

        [Fact]
        public async Task ObtenerInstrucciones_AjenaOMercadoPago_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var ajena = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.Transferencia);
            var mp = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, metodoPago: MetodoPago.MercadoPago);
            var sut = Sut.CompraTarjetaRegaloQuery(ctx, Settings().Object);

            Assert.Null(await sut.ObtenerInstruccionesAsync(ajena.CompraTarjetaRegaloId, usuario.UsuarioId + 1));
            Assert.Null(await sut.ObtenerInstruccionesAsync(mp.CompraTarjetaRegaloId, usuario.UsuarioId));
        }

        [Fact]
        public async Task ObtenerPorId_MapeaCompraODevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var compra = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 25000m, cantidad: 2,
                metodoPago: MetodoPago.Transferencia, mensaje: "Suerte");
            var sut = Sut.CompraTarjetaRegaloQuery(ctx, Settings().Object);

            var dto = await sut.ObtenerPorIdAsync(compra.CompraTarjetaRegaloId);

            Assert.NotNull(dto);
            Assert.Equal(50000m, dto!.Total);
            Assert.Equal("Suerte", dto.Mensaje);
            Assert.Equal(MetodoPago.Transferencia, dto.MetodoPago);
            Assert.Null(await sut.ObtenerPorIdAsync(9999));
        }

        [Fact]
        public async Task ObtenerDelUsuario_SoloPropiasYOrdenaPorFechaDesc()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var yo = TestDatabase.SeedUsuario(ctx);
            var otro = TestDatabase.SeedUsuario(ctx);
            var vieja = TestDatabase.SeedCompraTarjetaRegalo(ctx, yo, fechaCompra: DateTime.Now.AddDays(-2));
            var nueva = TestDatabase.SeedCompraTarjetaRegalo(ctx, yo, fechaCompra: DateTime.Now.AddDays(-1));
            TestDatabase.SeedCompraTarjetaRegalo(ctx, otro, fechaCompra: DateTime.Now);
            var sut = Sut.CompraTarjetaRegaloQuery(ctx, Settings().Object);

            var compras = await sut.ObtenerDelUsuarioAsync(yo.UsuarioId);

            Assert.Equal(new[] { nueva.CompraTarjetaRegaloId, vieja.CompraTarjetaRegaloId },
                compras.Select(c => c.CompraTarjetaRegaloId));
        }

        [Fact]
        public async Task ObtenerParaAdmin_FiltraPorEstadoYProyectaComprador()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx, email: "persona@test.local");
            var pendiente = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario);
            var pagada = TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, estado: EstadoCompraTarjetaRegalo.Pagada,
                metodoPago: MetodoPago.Transferencia);
            var sut = Sut.CompraTarjetaRegaloQuery(ctx, Settings().Object);

            var pagadas = await sut.ObtenerParaAdminAsync(EstadoCompraTarjetaRegalo.Pagada);
            var todas = await sut.ObtenerParaAdminAsync();

            var fila = Assert.Single(pagadas);
            Assert.Equal(pagada.CompraTarjetaRegaloId, fila.CompraTarjetaRegaloId);
            Assert.Equal("Test User", fila.CompradorNombre);
            Assert.Equal("persona@test.local", fila.CompradorEmail);
            Assert.Equal(MetodoPago.Transferencia, fila.MetodoPago);
            Assert.Equal(2, todas.Count);
            Assert.Contains(todas, c => c.CompraTarjetaRegaloId == pendiente.CompraTarjetaRegaloId);
        }
    }
}
