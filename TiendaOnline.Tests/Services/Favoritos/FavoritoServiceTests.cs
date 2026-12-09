using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Favoritos;
using TiendaOnline.Infrastructure.Services.Ofertas;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Favoritos
{
    /// <summary>
    /// Favoritos contra la DB real (SQLite in-memory): el corazón guarda una fila
    /// por (usuario, producto), el listado muestra solo productos activos y el
    /// toggle siempre devuelve el total real del usuario.
    /// </summary>
    public class FavoritoServiceTests
    {
        private static FavoritoQueryService Query(TiendaContext ctx)
            => new(ctx, new OfertaQueryService(ctx));

        private static FavoritoCommandService Command(TiendaContext ctx)
            => new(ctx);

        private static FavoritoUsuario SeedFavorito(TiendaContext ctx, int usuarioId, int productoId, DateTime? fecha = null)
        {
            var favorito = new FavoritoUsuario
            {
                UsuarioId = usuarioId,
                ProductoId = productoId,
                FechaAgregado = fecha ?? DateTime.Now
            };
            ctx.FavoritosUsuarios.Add(favorito);
            ctx.SaveChanges();
            return favorito;
        }

        // ------------------------------------------------------------------
        // Query
        // ------------------------------------------------------------------

        [Fact]
        public async Task ObtenerFavoritos_OtroUsuarioTieneLosSuyos_SoloDevuelveDelUsuario()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var otro = TestDatabase.SeedUsuario(ctx);
            var p1 = TestDatabase.SeedProducto(ctx, nombre: "P1");
            var p2 = TestDatabase.SeedProducto(ctx, nombre: "P2");
            var p3 = TestDatabase.SeedProducto(ctx, nombre: "P3");
            SeedFavorito(ctx, usuario.UsuarioId, p1.ProductoId);
            SeedFavorito(ctx, usuario.UsuarioId, p3.ProductoId);
            SeedFavorito(ctx, otro.UsuarioId, p2.ProductoId);
            var sut = Query(ctx);

            var favoritos = await sut.ObtenerFavoritosAsync(usuario.UsuarioId);

            Assert.Equal(2, favoritos.Count);
            Assert.DoesNotContain(favoritos, f => f.ProductoId == p2.ProductoId);
        }

        [Fact]
        public async Task ObtenerFavoritos_ProductoDadoDeBaja_NoSeMuestraNiCuenta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedFavorito(ctx, usuario.UsuarioId, producto.ProductoId);
            producto.Activo = false;
            await ctx.SaveChangesAsync();
            var sut = Query(ctx);

            var favoritos = await sut.ObtenerFavoritosAsync(usuario.UsuarioId);
            var ids = await sut.ObtenerIdsFavoritosAsync(usuario.UsuarioId);
            var cantidad = await sut.ContarAsync(usuario.UsuarioId);

            Assert.Empty(favoritos);
            Assert.Empty(ids);
            Assert.Equal(0, cantidad); // el badge no cuenta productos que ya no están
        }

        [Fact]
        public async Task ObtenerFavoritos_ConOfertaVigente_DevuelvePrecioEfectivo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m);
            SeedFavorito(ctx, usuario.UsuarioId, producto.ProductoId);
            var oferta = TestDatabase.SeedOferta(ctx, producto, precioOferta: 79.9m);
            var sut = Query(ctx);

            var favorito = Assert.Single(await sut.ObtenerFavoritosAsync(usuario.UsuarioId));

            Assert.Equal(100m, favorito.Precio);
            Assert.Equal(79.9m, favorito.PrecioOferta);
            Assert.Equal(oferta.FechaFin, favorito.FechaFinOferta);
        }

        [Fact]
        public async Task ObtenerFavoritos_VariosGuardados_OrdenaElMasRecientePrimero()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var viejo = TestDatabase.SeedProducto(ctx, nombre: "Viejo");
            var nuevo = TestDatabase.SeedProducto(ctx, nombre: "Nuevo");
            SeedFavorito(ctx, usuario.UsuarioId, viejo.ProductoId, DateTime.Now.AddDays(-2));
            SeedFavorito(ctx, usuario.UsuarioId, nuevo.ProductoId, DateTime.Now);
            var sut = Query(ctx);

            var favoritos = await sut.ObtenerFavoritosAsync(usuario.UsuarioId);

            Assert.Equal(new[] { nuevo.ProductoId, viejo.ProductoId }, favoritos.Select(f => f.ProductoId));
        }

        [Fact]
        public async Task EsFavorito_GuardadoYNoGuardado_RespondePorProducto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var guardado = TestDatabase.SeedProducto(ctx);
            var suelto = TestDatabase.SeedProducto(ctx);
            SeedFavorito(ctx, usuario.UsuarioId, guardado.ProductoId);
            var sut = Query(ctx);

            Assert.True(await sut.EsFavoritoAsync(usuario.UsuarioId, guardado.ProductoId));
            Assert.False(await sut.EsFavoritoAsync(usuario.UsuarioId, suelto.ProductoId));
        }

        // ------------------------------------------------------------------
        // Toggle
        // ------------------------------------------------------------------

        [Fact]
        public async Task Alternar_ProductoActivoSinFavorito_AgregaYDevuelveCantidad()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            var sut = Command(ctx);

            var resultado = await sut.AlternarAsync(usuario.UsuarioId, producto.ProductoId);

            Assert.True(resultado.EsFavorito);
            Assert.Equal(1, resultado.Cantidad);
            Assert.True(await ctx.FavoritosUsuarios.AnyAsync(
                f => f.UsuarioId == usuario.UsuarioId && f.ProductoId == producto.ProductoId));
            Assert.Empty(await ctx.Auditorias.ToListAsync()); // el toggle no se audita
        }

        [Fact]
        public async Task Alternar_YaGuardado_QuitaYDevuelveCantidad()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedFavorito(ctx, usuario.UsuarioId, producto.ProductoId);
            var sut = Command(ctx);

            var resultado = await sut.AlternarAsync(usuario.UsuarioId, producto.ProductoId);

            Assert.False(resultado.EsFavorito);
            Assert.Equal(0, resultado.Cantidad);
            Assert.False(await ctx.FavoritosUsuarios.AnyAsync(
                f => f.UsuarioId == usuario.UsuarioId && f.ProductoId == producto.ProductoId));
        }

        [Fact]
        public async Task Alternar_ProductoInactivo_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            producto.Activo = false;
            await ctx.SaveChangesAsync();
            var sut = Command(ctx);

            await Assert.ThrowsAsync<ProductoNoEncontradoException>(
                () => sut.AlternarAsync(usuario.UsuarioId, producto.ProductoId));

            Assert.Empty(await ctx.FavoritosUsuarios.ToListAsync());
        }

        [Fact]
        public async Task Alternar_ProductoInexistente_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var sut = Command(ctx);

            await Assert.ThrowsAsync<ProductoNoEncontradoException>(
                () => sut.AlternarAsync(usuario.UsuarioId, 999));

            Assert.Empty(await ctx.FavoritosUsuarios.ToListAsync());
        }

        [Fact]
        public async Task Alternar_FavoritoDeOtroUsuario_NoLoToca()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var propietario = TestDatabase.SeedUsuario(ctx);
            var otro = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedFavorito(ctx, propietario.UsuarioId, producto.ProductoId);
            var sut = Command(ctx);

            var resultado = await sut.AlternarAsync(otro.UsuarioId, producto.ProductoId);

            Assert.True(resultado.EsFavorito);
            Assert.Equal(1, resultado.Cantidad);
            Assert.True(await ctx.FavoritosUsuarios.AnyAsync(
                f => f.UsuarioId == propietario.UsuarioId && f.ProductoId == producto.ProductoId));
            Assert.Equal(2, await ctx.FavoritosUsuarios.CountAsync());
        }
    }
}
