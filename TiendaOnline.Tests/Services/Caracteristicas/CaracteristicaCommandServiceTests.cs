using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Caracteristicas
{
    /// <summary>
    /// Reglas del ABM de campos de ficha técnica: el campo pertenece a una
    /// categoría y no se repite dentro de ella (match case-insensitive y con
    /// trim, igual que el índice único de SQL Server). Eliminar la definición
    /// arrastra los valores cargados en los productos.
    /// </summary>
    public class CaracteristicaCommandServiceTests
    {
        [Fact]
        public async Task Crear_NombreConEspacios_LoGuardaNormalizado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            var sut = Sut.CaracteristicaCommand(ctx);

            await sut.CrearAsync(categoria.CategoriaId, "  Socket  ", 2);

            using var verify = db.CreateContext();
            var campo = await verify.CaracteristicasCategoria.SingleAsync();
            Assert.Equal("Socket", campo.Nombre);
            Assert.Equal(2, campo.Orden);
            Assert.Equal(categoria.CategoriaId, campo.CategoriaId);
        }

        [Fact]
        public async Task Crear_DuplicadoCaseInsensitive_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket");
            var sut = Sut.CaracteristicaCommand(ctx);

            var ex = await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.CrearAsync(categoria.CategoriaId, "socket", 0));

            Assert.Equal("Ya existe una característica con ese nombre en la categoría.", ex.Message);
            using var verify = db.CreateContext();
            Assert.Equal(1, await verify.CaracteristicasCategoria.CountAsync());
        }

        [Fact]
        public async Task Crear_MismoNombreEnOtraCategoria_EsValido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx, "Una");
            var otra = TestDatabase.SeedCategoria(ctx, "Otra");
            TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket");
            var sut = Sut.CaracteristicaCommand(ctx);

            await sut.CrearAsync(otra.CategoriaId, "Socket", 0);

            using var verify = db.CreateContext();
            Assert.Equal(2, await verify.CaracteristicasCategoria.CountAsync());
        }

        [Fact]
        public async Task Crear_CategoriaInexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CaracteristicaCommand(ctx);

            var ex = await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.CrearAsync(999, "Socket", 0));

            Assert.Equal("La categoría indicada no existe.", ex.Message);
        }

        [Fact]
        public async Task Crear_NombreVacio_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            var sut = Sut.CaracteristicaCommand(ctx);

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.CrearAsync(categoria.CategoriaId, "   ", 0));
        }

        [Fact]
        public async Task Crear_OrdenNegativo_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            var sut = Sut.CaracteristicaCommand(ctx);

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.CrearAsync(categoria.CategoriaId, "Socket", -1));
        }

        [Fact]
        public async Task Editar_Inexistente_Lanza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CaracteristicaCommand(ctx);

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.EditarAsync(999, "Socket", 0));
        }

        [Fact]
        public async Task Editar_NombreDuplicado_LanzaYConservaElOriginal()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var categoria = TestDatabase.SeedCategoria(ctx);
            var campo = TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Socket");
            TestDatabase.SeedCaracteristicaCategoria(ctx, categoria.CategoriaId, "Memoria");
            var sut = Sut.CaracteristicaCommand(ctx);

            await Assert.ThrowsAsync<CaracteristicaNoValidaException>(
                () => sut.EditarAsync(campo.CaracteristicaCategoriaId, "memoria", 5));

            using var verify = db.CreateContext();
            var intacto = await verify.CaracteristicasCategoria
                .SingleAsync(c => c.CaracteristicaCategoriaId == campo.CaracteristicaCategoriaId);
            Assert.Equal("Socket", intacto.Nombre);
            Assert.Equal(0, intacto.Orden);
        }

        [Fact]
        public async Task Eliminar_ConValoresDeProductos_BorraDefinicionYValores()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var campo = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
            {
                ProductoId = producto.ProductoId,
                CaracteristicaCategoriaId = campo.CaracteristicaCategoriaId,
                Valor = "AM5"
            });
            ctx.SaveChanges();
            var sut = Sut.CaracteristicaCommand(ctx);

            await sut.EliminarAsync(campo.CaracteristicaCategoriaId);

            using var verify = db.CreateContext();
            Assert.False(await verify.CaracteristicasCategoria
                .AnyAsync(c => c.CaracteristicaCategoriaId == campo.CaracteristicaCategoriaId));
            Assert.False(await verify.CaracteristicasProducto
                .AnyAsync(v => v.CaracteristicaCategoriaId == campo.CaracteristicaCategoriaId));
        }
    }
}
