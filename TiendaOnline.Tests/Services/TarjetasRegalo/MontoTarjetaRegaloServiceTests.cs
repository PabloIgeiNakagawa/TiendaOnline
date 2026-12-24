using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Catálogo de denominaciones editable por el admin: monto positivo con
    /// hasta dos decimales, único, orden no negativo y activo/inactivo.
    /// </summary>
    public class MontoTarjetaRegaloServiceTests
    {
        [Fact]
        public async Task Crear_Valido_PersisteActivoYDevuelveId()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.MontoTarjetaRegalo(ctx);

            var id = await sut.CrearAsync(new CrearMontoTarjetaRegaloDto(25000m, 2));

            using var verify = db.CreateContext();
            var monto = await verify.MontosTarjetaRegalo.AsNoTracking().SingleAsync(m => m.MontoTarjetaRegaloId == id);
            Assert.Equal(25000m, monto.Monto);
            Assert.Equal(2, monto.Orden);
            Assert.True(monto.Activo);
        }

        [Fact]
        public async Task Crear_MontoDuplicado_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m);
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearAsync(new CrearMontoTarjetaRegaloDto(10000m, 0)));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-100)]
        [InlineData(10.555)]
        public async Task Crear_MontoInvalido_Lanza(decimal monto)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearAsync(new CrearMontoTarjetaRegaloDto(monto, 0)));
        }

        [Fact]
        public async Task Crear_OrdenNegativo_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.CrearAsync(new CrearMontoTarjetaRegaloDto(10000m, -1)));
        }

        [Fact]
        public async Task Editar_Valido_ActualizaMontoActivoYOrden()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var original = TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m, orden: 0);
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await sut.EditarAsync(original.MontoTarjetaRegaloId, new EditarMontoTarjetaRegaloDto(12000m, false, 5));

            using var verify = db.CreateContext();
            var monto = await verify.MontosTarjetaRegalo.AsNoTracking()
                .SingleAsync(m => m.MontoTarjetaRegaloId == original.MontoTarjetaRegaloId);
            Assert.Equal(12000m, monto.Monto);
            Assert.False(monto.Activo);
            Assert.Equal(5, monto.Orden);
        }

        [Fact]
        public async Task Editar_Inexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.EditarAsync(999, new EditarMontoTarjetaRegaloDto(10000m, true, 0)));
        }

        [Fact]
        public async Task Editar_MontoDeOtraDenominacion_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m, orden: 0);
            var segunda = TestDatabase.SeedMontoTarjetaRegalo(ctx, 25000m, orden: 1);
            var sut = Sut.MontoTarjetaRegalo(ctx);

            await Assert.ThrowsAsync<TarjetaRegaloNoValidaException>(
                () => sut.EditarAsync(segunda.MontoTarjetaRegaloId, new EditarMontoTarjetaRegaloDto(10000m, true, 1)));
        }

        [Fact]
        public async Task ObtenerActivos_ExcluyeInactivosYOrdenaPorOrdenLuegoMonto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 50000m, orden: 2);
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 10000m, orden: 1);
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 25000m, orden: 1);
            TestDatabase.SeedMontoTarjetaRegalo(ctx, 100000m, orden: 0, activo: false);
            var sut = Sut.MontoTarjetaRegalo(ctx);

            var activos = await sut.ObtenerActivosAsync();
            var todos = await sut.ObtenerTodosAsync();

            Assert.Equal(new[] { 10000m, 25000m, 50000m }, activos.Select(m => m.Monto));
            Assert.Equal(4, todos.Count);
        }
    }
}
