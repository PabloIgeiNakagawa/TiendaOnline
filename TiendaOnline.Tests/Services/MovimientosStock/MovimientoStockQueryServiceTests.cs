using TiendaOnline.Application.MovimientosStock.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.MovimientosStock;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Services.MovimientosStock
{
    /// <summary>
    /// Datos del form de devolución: estado, cliente e ítems comprados con lo ya
    /// devuelto. La query corre contra SQLite real, sin materializar el pedido.
    /// </summary>
    public class MovimientoStockQueryServiceTests
    {
        private static MovimientoStockQueryService Sut(TiendaContext ctx) => new(ctx);

        [Fact]
        public async Task ObtenerDatosDeDevolucion_PedidoEnviado_DevuelveItemsYLoYaDevuelto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var productoA = TestDatabase.SeedProducto(ctx, precio: 50m, nombre: "Producto A");
            var productoB = TestDatabase.SeedProducto(ctx, precio: 80m, nombre: "Producto B");

            var pedido = TestDatabase.SeedPedido(ctx, usuario, productoA, cantidad: 2, precioUnitario: 50m,
                estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado);

            // Segundo ítem del mismo pedido, con una devolución parcial del primero.
            ctx.DetallesPedido.Add(new DetallePedido
            {
                PedidoId = pedido.PedidoId,
                ProductoId = productoB.ProductoId,
                Cantidad = 1,
                PrecioUnitario = 80m
            });
            ctx.MovimientosStock.Add(new MovimientoStock
            {
                ProductoId = productoA.ProductoId,
                Cantidad = 1,
                Tipo = TipoMovimiento.Devolucion,
                Fecha = DateTime.Now,
                PedidoId = pedido.PedidoId,
                Observaciones = "Devolución parcial"
            });
            await ctx.SaveChangesAsync();

            var datos = await Sut(ctx).ObtenerDatosDeDevolucionAsync(pedido.PedidoId);

            Assert.NotNull(datos);
            Assert.True(datos.AdmiteDevolucion);
            Assert.Equal($"{usuario.Nombre} {usuario.Apellido}", datos.ClienteNombre);
            Assert.Equal(2, datos.Items.Count);

            var itemA = Assert.Single(datos.Items, i => i.ProductoId == productoA.ProductoId);
            Assert.Equal("Producto A", itemA.ProductoNombre);
            Assert.Equal(2, itemA.CantidadComprada);
            Assert.Equal(1, itemA.CantidadDevuelta);

            var itemB = Assert.Single(datos.Items, i => i.ProductoId == productoB.ProductoId);
            Assert.Equal(1, itemB.CantidadComprada);
            Assert.Equal(0, itemB.CantidadDevuelta);
        }

        [Fact]
        public async Task ObtenerDatosDeDevolucion_PedidoNuevo_NoAdmiteDevolucion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Nuevo, estadoPago: EstadoPago.Pendiente);

            var datos = await Sut(ctx).ObtenerDatosDeDevolucionAsync(pedido.PedidoId);

            Assert.NotNull(datos);
            Assert.False(datos.AdmiteDevolucion);
        }

        [Fact]
        public async Task ObtenerMovimientosPaginados_PaginaYCantidadInvalidas_Sanea()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var producto = TestDatabase.SeedProducto(seed);
                seed.MovimientosStock.AddRange(
                    new MovimientoStock
                    {
                        ProductoId = producto.ProductoId,
                        Cantidad = 3,
                        Tipo = TipoMovimiento.EntradaStock,
                        Fecha = DateTime.Now.AddMinutes(-2),
                        Observaciones = "Alta"
                    },
                    new MovimientoStock
                    {
                        ProductoId = producto.ProductoId,
                        Cantidad = -1,
                        Tipo = TipoMovimiento.SalidaVenta,
                        Fecha = DateTime.Now.AddMinutes(-1),
                        Observaciones = "Venta"
                    });
                await seed.SaveChangesAsync();
            }
            await using var ctx = db.CreateContext();

            var resultado = await Sut(ctx).ObtenerMovimientosPaginadosAsync(new MovimientoFiltrosDto
            {
                Pagina = 0,
                RegistrosPorPagina = 0
            });

            Assert.Equal(1, resultado.PaginaActual);
            Assert.Equal(20, resultado.RegistrosPorPagina);
            Assert.Equal(2, resultado.TotalRegistros);
            Assert.Equal(2, resultado.Items.Count());
            Assert.Empty(ctx.ChangeTracker.Entries()); // AsNoTracking
        }

        [Fact]
        public async Task ObtenerMovimientosPaginados_CantidadExcesiva_AcotaAlTope()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var producto = TestDatabase.SeedProducto(seed);
                seed.MovimientosStock.Add(new MovimientoStock
                {
                    ProductoId = producto.ProductoId,
                    Cantidad = 1,
                    Tipo = TipoMovimiento.EntradaStock,
                    Fecha = DateTime.Now,
                    Observaciones = "Alta"
                });
                await seed.SaveChangesAsync();
            }
            await using var ctx = db.CreateContext();

            var resultado = await Sut(ctx).ObtenerMovimientosPaginadosAsync(new MovimientoFiltrosDto
            {
                Pagina = -4,
                RegistrosPorPagina = 500
            });

            Assert.Equal(1, resultado.PaginaActual);
            Assert.Equal(100, resultado.RegistrosPorPagina);
            Assert.Single(resultado.Items);
        }

        [Fact]
        public async Task ObtenerMovimientosPaginados_PaginaEnorme_NoDesbordaYDevuelveVacio()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var producto = TestDatabase.SeedProducto(seed);
                seed.MovimientosStock.Add(new MovimientoStock
                {
                    ProductoId = producto.ProductoId,
                    Cantidad = 1,
                    Tipo = TipoMovimiento.EntradaStock,
                    Fecha = DateTime.Now,
                    Observaciones = "Alta"
                });
                await seed.SaveChangesAsync();
            }
            await using var ctx = db.CreateContext();

            var resultado = await Sut(ctx).ObtenerMovimientosPaginadosAsync(new MovimientoFiltrosDto
            {
                Pagina = int.MaxValue,
                RegistrosPorPagina = 10
            });

            Assert.Empty(resultado.Items);
            Assert.Equal(int.MaxValue, resultado.PaginaActual);
            Assert.Equal(int.MaxValue, resultado.DesdeRegistro);
            Assert.Equal(1, resultado.HastaRegistro);
        }

        [Fact]
        public async Task ObtenerDatosDeDevolucion_PedidoInexistente_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var datos = await Sut(ctx).ObtenerDatosDeDevolucionAsync(999_999);

            Assert.Null(datos);
        }
    }
}
