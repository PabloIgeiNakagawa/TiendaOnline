using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Categorias;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.Categorias
{
    /// <summary>
    /// El guard de alta/edición de producto exige una categoría con padre y sin
    /// hijos. La condición se resuelve en una sola consulta contra la DB real.
    /// </summary>
    public class CategoriaQueryServiceTests
    {
        private static CategoriaQueryService Sut(TiendaContext ctx) => new(ctx);

        private static Categoria SembrarHija(TiendaContext ctx, Categoria padre, string nombre)
        {
            var hija = TestDatabase.SeedCategoria(ctx, nombre);
            hija.CategoriaPadreId = padre.CategoriaId;
            ctx.SaveChanges();
            return hija;
        }

        [Fact]
        public async Task EsCategoriaHoja_ConPadreYSinHijos_True()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var padre = TestDatabase.SeedCategoria(ctx, "Padre");
            var hoja = SembrarHija(ctx, padre, "Hoja");

            var esHoja = await Sut(ctx).EsCategoriaHojaAsync(hoja.CategoriaId);

            Assert.True(esHoja);
        }

        [Fact]
        public async Task EsCategoriaHoja_ConHijos_False()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var padre = TestDatabase.SeedCategoria(ctx, "Padre");
            var hoja = SembrarHija(ctx, padre, "Hoja");
            SembrarHija(ctx, hoja, "Nieta");

            var esHoja = await Sut(ctx).EsCategoriaHojaAsync(hoja.CategoriaId);

            Assert.False(esHoja);
        }

        [Fact]
        public async Task EsCategoriaHoja_RaizSinHijos_False()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var raiz = TestDatabase.SeedCategoria(ctx, "Raíz");

            var esHoja = await Sut(ctx).EsCategoriaHojaAsync(raiz.CategoriaId);

            Assert.False(esHoja);
        }

        [Fact]
        public async Task EsCategoriaHoja_Inexistente_False()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var esHoja = await Sut(ctx).EsCategoriaHojaAsync(999_999);

            Assert.False(esHoja);
        }
    }
}
