using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Ofertas;
using TiendaOnline.Infrastructure.Services.Productos;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Productos
{
    /// <summary>
    /// La ficha pública se arma con los campos de la categoría actual del
    /// producto, en el orden configurado y solo con valor cargado: un campo
    /// sin valor no aparece y un valor huérfano de otra categoría tampoco.
    /// </summary>
    public class ProductoQueryServiceFichaTests
    {
        private static ProductoQueryService Sut(TiendaContext ctx)
            => new(ctx, new OfertaQueryService(ctx));

        [Fact]
        public async Task Ficha_MuestraSoloCamposConValorDeLaCategoriaOrdenados()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var memoria = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Memoria", orden: 2);
            var socket = TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket", orden: 1);
            TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Formato", orden: 3);
            ctx.CaracteristicasProducto.AddRange(
                new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = memoria.CaracteristicaCategoriaId,
                    Valor = "DDR5"
                },
                new CaracteristicaProducto
                {
                    ProductoId = producto.ProductoId,
                    CaracteristicaCategoriaId = socket.CaracteristicaCategoriaId,
                    Valor = "AM5"
                });

            // Valor huérfano de otra categoría: la ficha no lo muestra.
            var otraCategoria = TestDatabase.SeedCategoria(ctx, "Otra");
            var ruido = TestDatabase.SeedCaracteristicaCategoria(ctx, otraCategoria.CategoriaId, "Ruido");
            ctx.CaracteristicasProducto.Add(new CaracteristicaProducto
            {
                ProductoId = producto.ProductoId,
                CaracteristicaCategoriaId = ruido.CaracteristicaCategoriaId,
                Valor = "no debería verse"
            });
            ctx.SaveChanges();
            var sut = Sut(ctx);

            var dto = await sut.ObtenerProductoAsync(producto.ProductoId, CancellationToken.None);

            Assert.NotNull(dto);
            Assert.Equal(["Socket", "Memoria"], dto!.Caracteristicas.Select(c => c.Nombre).ToList());
            Assert.Equal(["AM5", "DDR5"], dto.Caracteristicas.Select(c => c.Valor).ToList());
        }

        [Fact]
        public async Task Ficha_SinValores_QuedaVacia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            TestDatabase.SeedCaracteristicaCategoria(ctx, producto.CategoriaId, "Socket");
            var sut = Sut(ctx);

            var dto = await sut.ObtenerProductoAsync(producto.ProductoId, CancellationToken.None);

            Assert.NotNull(dto);
            Assert.Empty(dto!.Caracteristicas);
        }
    }
}
