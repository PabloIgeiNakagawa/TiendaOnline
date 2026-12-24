using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Resenas.Commands;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Resenas;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Resenas
{
    /// <summary>
    /// Reseñas contra la DB real (SQLite in-memory): solo reseña quien tiene una
    /// compra entregada y cobrada del producto, una fila por (usuario, producto)
    /// que se edita al volver a guardar, y el resumen público promedia en memoria.
    /// </summary>
    public class ResenaServiceTests
    {
        private static ResenaQueryService Query(TiendaContext ctx) => new(ctx);

        private static ResenaCommandService Command(TiendaContext ctx) => new(ctx);

        private static Pedido SeedCompraEntregada(TiendaContext ctx, Usuario usuario, Producto producto,
            DateTime? fechaEntrega = null)
            => TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Entregado,
                estadoPago: EstadoPago.Aprobado,
                fechaEntrega: fechaEntrega);

        // ------------------------------------------------------------------
        // Query
        // ------------------------------------------------------------------

        [Fact]
        public async Task ObtenerResumen_SinResenas_DevuelvePromedioCeroYListaVacia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);

            var resumen = await Query(ctx).ObtenerResumenAsync(producto.ProductoId);

            Assert.Equal(0m, resumen.Promedio);
            Assert.Equal(0, resumen.Total);
            Assert.Empty(resumen.Resenas);
        }

        [Fact]
        public async Task ObtenerResumen_VariasResenas_CalculaPromedioAbreviaAutorYOrdenaRecientesPrimero()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var producto = TestDatabase.SeedProducto(ctx);
            var primero = TestDatabase.SeedUsuario(ctx);
            primero.Nombre = "Pablo";
            primero.Apellido = "Iglesias";
            var segundo = TestDatabase.SeedUsuario(ctx);
            segundo.Nombre = "Ana";
            segundo.Apellido = "Suarez";
            var tercero = TestDatabase.SeedUsuario(ctx);
            await ctx.SaveChangesAsync();
            TestDatabase.SeedResena(ctx, primero, producto, 5, "Excelente", fechaCreacion: DateTime.Now.AddDays(-1));
            TestDatabase.SeedResena(ctx, segundo, producto, 4, "Bien", fechaCreacion: DateTime.Now.AddDays(-2));
            TestDatabase.SeedResena(ctx, tercero, producto, 4, null, fechaCreacion: DateTime.Now.AddDays(-3));

            var resumen = await Query(ctx).ObtenerResumenAsync(producto.ProductoId);

            Assert.Equal(4.3m, resumen.Promedio); // (5+4+4)/3 = 4.333... → 4.3
            Assert.Equal(3, resumen.Total);
            Assert.Equal(new[] { "Pablo I.", "Ana S.", "Test U." }, resumen.Resenas.Select(r => r.Autor));
            Assert.Equal(new[] { 5, 4, 4 }, resumen.Resenas.Select(r => r.Puntuacion));
            Assert.Equal("Excelente", resumen.Resenas[0].Comentario);
            Assert.Null(resumen.Resenas[2].Comentario);
        }

        [Fact]
        public async Task ObtenerResumen_SoloResenasDelProducto_NoMezclaOtro()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, nombre: "P1");
            var otro = TestDatabase.SeedProducto(ctx, nombre: "P2");
            TestDatabase.SeedResena(ctx, usuario, producto, 5, "Del producto");
            TestDatabase.SeedResena(ctx, usuario, otro, 1, "Del otro");

            var resumen = await Query(ctx).ObtenerResumenAsync(producto.ProductoId);

            var resena = Assert.Single(resumen.Resenas);
            Assert.Equal("Del producto", resena.Comentario);
            Assert.Equal(5m, resumen.Promedio);
        }

        [Fact]
        public async Task ObtenerEstadoUsuario_CompraEntregadaSinResena_PuedeResenarSinMiResena()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);

            var estado = await Query(ctx).ObtenerEstadoUsuarioAsync(usuario.UsuarioId, producto.ProductoId);

            Assert.True(estado.PuedeResenar);
            Assert.Null(estado.MiResena);
        }

        [Fact]
        public async Task ObtenerEstadoUsuario_ConResena_DevuelveMiResenaYPuedeEditar()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);
            TestDatabase.SeedResena(ctx, usuario, producto, 4, "Mi comentario");

            var estado = await Query(ctx).ObtenerEstadoUsuarioAsync(usuario.UsuarioId, producto.ProductoId);

            Assert.True(estado.PuedeResenar);
            Assert.NotNull(estado.MiResena);
            Assert.Equal(4, estado.MiResena!.Puntuacion);
            Assert.Equal("Mi comentario", estado.MiResena.Comentario);
        }

        [Theory]
        [InlineData(EstadoPedido.Nuevo, EstadoPago.Pendiente)]
        [InlineData(EstadoPedido.EnPreparacion, EstadoPago.Aprobado)]
        [InlineData(EstadoPedido.Enviado, EstadoPago.Aprobado)]
        [InlineData(EstadoPedido.Cancelado, EstadoPago.Rechazado)]
        [InlineData(EstadoPedido.Entregado, EstadoPago.Reembolsado)]
        public async Task ObtenerEstadoUsuario_PedidoNoValido_NoPuedeResenar(EstadoPedido estado, EstadoPago pago)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            TestDatabase.SeedPedido(ctx, usuario, producto, 1, estado: estado, estadoPago: pago);

            var resultado = await Query(ctx).ObtenerEstadoUsuarioAsync(usuario.UsuarioId, producto.ProductoId);

            Assert.False(resultado.PuedeResenar);
            Assert.Null(resultado.MiResena);
        }

        [Fact]
        public async Task ObtenerEstadoUsuario_CompraEntregadaDeOtroProducto_NoPuedeResenar()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var comprado = TestDatabase.SeedProducto(ctx, nombre: "Comprado");
            var otro = TestDatabase.SeedProducto(ctx, nombre: "Otro");
            SeedCompraEntregada(ctx, usuario, comprado);

            var resultado = await Query(ctx).ObtenerEstadoUsuarioAsync(usuario.UsuarioId, otro.ProductoId);

            Assert.False(resultado.PuedeResenar);
        }

        // ------------------------------------------------------------------
        // Command
        // ------------------------------------------------------------------

        [Fact]
        public async Task Guardar_CompraEntregada_CreaResenaConPedidoYAudita()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = SeedCompraEntregada(ctx, usuario, producto);
            var antes = DateTime.Now.AddSeconds(-1);

            var resultado = await Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "  Muy bueno  "));

            Assert.True(resultado.EsNueva);
            var resena = await ctx.ResenasProducto.AsNoTracking().SingleAsync();
            Assert.Equal(usuario.UsuarioId, resena.UsuarioId);
            Assert.Equal(producto.ProductoId, resena.ProductoId);
            Assert.Equal(pedido.PedidoId, resena.PedidoId);
            Assert.Equal(5, resena.Puntuacion);
            Assert.Equal("Muy bueno", resena.Comentario);
            Assert.Null(resena.FechaEdicion);
            Assert.True(resena.FechaCreacion >= antes);

            var auditoria = Assert.Single(await ctx.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == nameof(ResenaProducto))
                .ToListAsync());
            Assert.Contains("Creó", auditoria.Accion);
        }

        [Fact]
        public async Task Guardar_ComentarioVacio_GuardaNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);

            await Command(ctx).GuardarAsync(usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 4, "   "));

            var resena = await ctx.ResenasProducto.AsNoTracking().SingleAsync();
            Assert.Null(resena.Comentario);
        }

        [Fact]
        public async Task Guardar_ComentarioDemasiadoLargo_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);

            await Assert.ThrowsAsync<ResenaNoValidaException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, new string('a', 1001))));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(6)]
        [InlineData(-1)]
        public async Task Guardar_PuntuacionFueraDeRango_LanzaYNoGuarda(int puntuacion)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);

            await Assert.ThrowsAsync<ResenaNoValidaException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, puntuacion, null)));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Theory]
        [InlineData(EstadoPedido.Nuevo, EstadoPago.Pendiente)]
        [InlineData(EstadoPedido.EnPreparacion, EstadoPago.Aprobado)]
        [InlineData(EstadoPedido.Enviado, EstadoPago.Aprobado)]
        [InlineData(EstadoPedido.Cancelado, EstadoPago.Rechazado)]
        [InlineData(EstadoPedido.Entregado, EstadoPago.Pendiente)]
        [InlineData(EstadoPedido.Entregado, EstadoPago.Reembolsado)]
        public async Task Guardar_SinCompraEntregadaYAprobada_LanzaYNoGuarda(EstadoPedido estado, EstadoPago pago)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            TestDatabase.SeedPedido(ctx, usuario, producto, 1, estado: estado, estadoPago: pago);

            await Assert.ThrowsAsync<ResenaNoValidaException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "Intento")));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Fact]
        public async Task Guardar_CompraDeOtroUsuario_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var comprador = TestDatabase.SeedUsuario(ctx);
            var tercero = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, comprador, producto);

            await Assert.ThrowsAsync<ResenaNoValidaException>(() => Command(ctx).GuardarAsync(
                tercero.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "No la compré")));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Fact]
        public async Task Guardar_CompraEntregadaDeOtroProducto_LanzaYNoGuarda()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var comprado = TestDatabase.SeedProducto(ctx, nombre: "Comprado");
            var otro = TestDatabase.SeedProducto(ctx, nombre: "Otro");
            SeedCompraEntregada(ctx, usuario, comprado);

            await Assert.ThrowsAsync<ResenaNoValidaException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(otro.ProductoId, 5, "Otro")));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Fact]
        public async Task Guardar_ProductoInactivo_LanzaProductoNoEncontrado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto);
            producto.Activo = false;
            await ctx.SaveChangesAsync();

            await Assert.ThrowsAsync<ProductoNoEncontradoException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "Ya no está")));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Fact]
        public async Task Guardar_ProductoInexistente_LanzaProductoNoEncontrado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);

            await Assert.ThrowsAsync<ProductoNoEncontradoException>(() => Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(999, 5, "Fantasma")));

            Assert.Empty(await ctx.ResenasProducto.ToListAsync());
        }

        [Fact]
        public async Task Guardar_YaResenado_EditaLaMismaFila()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = SeedCompraEntregada(ctx, usuario, producto);
            var original = TestDatabase.SeedResena(ctx, usuario, producto, 3, "Regular", fechaCreacion: DateTime.Now.AddDays(-5));
            var creacionOriginal = original.FechaCreacion;

            var resultado = await Command(ctx).GuardarAsync(
                usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "Mucho mejor"));

            Assert.False(resultado.EsNueva);
            var resena = await ctx.ResenasProducto.AsNoTracking().SingleAsync();
            Assert.Equal(original.ResenaProductoId, resena.ResenaProductoId);
            Assert.Equal(5, resena.Puntuacion);
            Assert.Equal("Mucho mejor", resena.Comentario);
            Assert.Equal(pedido.PedidoId, resena.PedidoId);
            Assert.Equal(creacionOriginal, resena.FechaCreacion);
            Assert.NotNull(resena.FechaEdicion);

            // El seed usa SaveChanges sync (sin captura de auditoría): la fila
            // de auditoría es la del update del command.
            var auditoria = Assert.Single(await ctx.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == nameof(ResenaProducto))
                .ToListAsync());
            Assert.Contains("Actualizó", auditoria.Accion);
        }

        [Fact]
        public async Task Guardar_VariosPedidosEntregados_TomaElMasReciente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            SeedCompraEntregada(ctx, usuario, producto, fechaEntrega: DateTime.Now.AddDays(-10));
            var reciente = SeedCompraEntregada(ctx, usuario, producto, fechaEntrega: DateTime.Now.AddDays(-1));

            await Command(ctx).GuardarAsync(usuario.UsuarioId, new GuardarResenaDto(producto.ProductoId, 5, "Recompra"));

            var resena = await ctx.ResenasProducto.AsNoTracking().SingleAsync();
            Assert.Equal(reciente.PedidoId, resena.PedidoId);
        }
    }
}
