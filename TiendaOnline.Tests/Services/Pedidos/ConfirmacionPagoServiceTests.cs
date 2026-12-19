using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Pedidos
{
    /// <summary>
    /// Tests de ConfirmarPagoAsync: el corazón del flujo de dinero.
    /// Idempotencia, integridad de montos, reserva de stock y estados,
    /// siempre con el motivo tipado del resultado (no basta el bool).
    /// </summary>
    public class ConfirmacionPagoServiceTests
    {
        private static InfoPagoDto Info(int pedidoId, string estado, decimal monto, string transaccion = "tx-1")
            => new() { PedidoId = pedidoId, Estado = estado, MontoPagado = monto, TransaccionId = transaccion };

        // ------------------------------------------------------------------
        // Casos de rechazo sin cambios
        // ------------------------------------------------------------------

        [Fact]
        public async Task ConfirmarPago_PedidoInexistente_FallaPedidoNoEncontrado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(99999, "approved", 100m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.PedidoNoEncontrado, resultado.Motivo);
        }

        [Fact]
        public async Task ConfirmarPago_YaAprobado_RetornaYaConfirmado_SinCambios()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                transaccionId: "tx-orig");
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            // Retry benigno: está en el bucket de éxito (el cliente puede avanzar) sin re-procesar.
            Assert.True(resultado.Confirmado);
            Assert.Equal(MotivoPago.YaConfirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
            Assert.Equal("tx-orig", pedidoDb.TransaccionPagoId); // no pisa la transacción ya registrada

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock); // no descuenta stock dos veces
        }

        [Fact]
        public async Task ConfirmarPago_MontoDivergente_FallaMontoNoCoincide_NoConfirma()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 5m);
            var sut = Sut.ConfirmacionPago(ctx);

            // MP reporta un monto mayor al que el sistema calculó (200 + 5 = 205)
            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 210m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.MontoNoCoincide, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Pendiente, pedidoDb.EstadoPago);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock);
        }

        [Fact]
        public async Task ConfirmarPago_StockInsuficiente_FallaStockInsuficiente_YNoDescuenta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 1);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 3);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 300m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.StockInsuficiente, resultado.Motivo);

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(1, stock);

            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Pendiente, pedidoDb.EstadoPago);
        }

        [Fact]
        public async Task ConfirmarPago_PedidoVencido_FallaPedidoVencido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                fechaPedido: DateTime.Now.AddHours(-25)); // > TiempoMaximoPagoPendiente (24h)
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.PedidoVencido, resultado.Motivo);

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock);
        }

        [Fact]
        public async Task ConfirmarPago_AprobacionSobrePedidoCancelado_FallaEstadoIncoherente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.Cancelado);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, resultado.Motivo);

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock);
        }

        [Fact]
        public async Task ConfirmarPago_EstadoMpNoManejado_FallaEstadoNoManejado_SinCambios()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            // MP manda "in_process" (pago a confirmar): sin acción definida, nada toca nada.
            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "in_process", 200m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.EstadoNoManejado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Pendiente, pedidoDb.EstadoPago);
        }

        // ------------------------------------------------------------------
        // Flujo feliz y demás estados de MP
        // ------------------------------------------------------------------

        [Fact]
        public async Task ConfirmarPago_MontoExacto_ConfirmaYGeneraSalidaVenta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 5m);
            var sut = Sut.ConfirmacionPago(ctx);

            var total = 2 * 100m + 5m;
            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", total));

            Assert.True(resultado.Confirmado);
            Assert.Equal(MotivoPago.Confirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
            Assert.Equal(EstadoPedido.EnPreparacion, pedidoDb.Estado);
            Assert.NotNull(pedidoDb.FechaEnPreparacion);
            Assert.Equal("tx-1", pedidoDb.TransaccionPagoId);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(3, stock); // 5 - 2

            var movimiento = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId)
                .SingleAsync();
            Assert.Equal(TipoMovimiento.SalidaVenta, movimiento.Tipo);
            Assert.Equal(-2, movimiento.Cantidad);
        }

        [Fact]
        public async Task ConfirmarPago_Rechazado_MarcaEstadoPagoRechazado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "rejected", 200m));

            // "Confirmado" para MP significa "señal aplicada", acá el pago quedó rechazado.
            Assert.True(resultado.Confirmado);
            Assert.Equal(MotivoPago.Confirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.Equal(EstadoPedido.Nuevo, pedidoDb.Estado); // rechazo no cancela el pedido

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock); // rechazado no toca stock
        }

        [Fact]
        public async Task ConfirmarPago_Cancelled_MarcaPedidoCancelado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "cancelled", 200m));

            Assert.True(resultado.Confirmado);
            Assert.Equal(MotivoPago.Confirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.NotNull(pedidoDb.FechaCancelado);
        }

        [Fact]
        public async Task ConfirmarPago_RechazadoDosVeces_ElSegundoNoPisaLaTransaccion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var primera = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "rejected", 200m, transaccion: "tx-1"));
            var reintento = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "rejected", 200m, transaccion: "tx-2"));

            Assert.True(primera.Confirmado);
            Assert.False(reintento.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, reintento.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.Equal("tx-1", pedidoDb.TransaccionPagoId);
        }

        [Fact]
        public async Task ConfirmarPago_RechazadoSobreAprobado_FallaEstadoIncoherente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado, transaccionId: "tx-ok");
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "declined", 200m, transaccion: "tx-rechazo"));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
            Assert.Equal("tx-ok", pedidoDb.TransaccionPagoId);
        }

        [Fact]
        public async Task ConfirmarPago_CancelledDosVeces_ElSegundoNoTocaNada()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var primera = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "cancelled", 200m, transaccion: "tx-1"));
            var reintento = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "cancelled", 200m, transaccion: "tx-2"));

            Assert.True(primera.Confirmado);
            Assert.False(reintento.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, reintento.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.Equal("tx-1", pedidoDb.TransaccionPagoId);
        }

        [Fact]
        public async Task ConfirmarPago_CancelledSobreRechazado_IgualCancelaElPedido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var rechazo = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "rejected", 200m, transaccion: "tx-rechazo"));
            var cancelacion = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "cancelled", 200m, transaccion: "tx-cancel"));

            Assert.True(rechazo.Confirmado);
            Assert.True(cancelacion.Confirmado);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.Equal("tx-cancel", pedidoDb.TransaccionPagoId);
            Assert.NotNull(pedidoDb.FechaCancelado);
        }

        [Fact]
        public async Task ConfirmarPago_CancelledSobreAprobado_FallaEstadoIncoherente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado, transaccionId: "tx-ok");
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "cancelled", 200m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.EnPreparacion, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
        }

        [Fact]
        public async Task ConfirmarPago_Refunded_SobrePedidoNoAprobado_FallaEstadoIncoherente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 200m));

            Assert.False(resultado.Confirmado);
            Assert.Equal(MotivoPago.EstadoIncoherente, resultado.Motivo);
        }

        [Fact]
        public async Task ConfirmarPago_Refunded_CuandoAprobado_CancelaPedidoYDevuelveStock()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            // Stock 3 = las 2 unidades ya reservadas por la aprobación.
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 200m));

            Assert.True(resultado.Confirmado);
            Assert.Equal(MotivoPago.Confirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Reembolsado, pedidoDb.EstadoPago);
            // El reembolso de un pedido en preparación también lo cancela: no
            // puede seguir activo (cola de reparto, envío) con la plata devuelta.
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.NotNull(pedidoDb.FechaCancelado);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock); // 3 + 2 devueltas

            var devolucion = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId)
                .SingleAsync();
            Assert.Equal(TipoMovimiento.CancelacionPedido, devolucion.Tipo);
            Assert.Equal(2, devolucion.Cantidad);
        }

        [Fact]
        public async Task ConfirmarPago_Refunded_CuandoEnviado_NoCancelaNiDevuelveStock()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.Enviado, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 200m));

            Assert.True(resultado.Confirmado);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPago.Reembolsado, pedidoDb.EstadoPago);
            // La mercadería ya salió: la devolución física la procesa el admin
            // (flujo de devolución de stock), no el webhook.
            Assert.Equal(EstadoPedido.Enviado, pedidoDb.Estado);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(3, stock);
            Assert.False(await verify.MovimientosStock.AnyAsync(m => m.PedidoId == pedido.PedidoId));
        }

        [Fact]
        public async Task ConfirmarPago_DobleRefund_DevuelveStockUnaVez()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.ConfirmacionPago(ctx);

            var primera = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 200m));
            var reintento = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 200m, transaccion: "tx-2"));

            Assert.True(primera.Confirmado);
            Assert.False(reintento.Confirmado);

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock); // una sola devolución

            var devoluciones = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId).ToListAsync();
            Assert.Single(devoluciones);
        }

        [Fact]
        public async Task ObtenerDatosParaPago_Reembolsado_LanzaNoCancelable()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Reembolsado);
            var sut = Sut.ConfirmacionPago(ctx);

            // Un pedido reembolsado no puede volver a pagarse desde el link de
            // reintento: la plata ya volvió y el claim de aprobación lo rechazaría.
            await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.ObtenerDatosParaPagoAsync(pedido.PedidoId));
        }

        [Fact]
        public async Task ConfirmarPago_DobleConfirmacion_ReservaUnaVezYElReintentoNoPisaLaTransaccion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            var primera = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));
            var reintento = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m, transaccion: "tx-reintento"));

            Assert.True(primera.Confirmado);
            Assert.True(reintento.Confirmado);
            Assert.Equal(MotivoPago.YaConfirmado, reintento.Motivo); // retry benigno: no repite la reserva

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal("tx-1", pedidoDb.TransaccionPagoId); // el reintento no pisa la transacción aprobada

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(3, stock); // 5 - 2, reservado una sola vez

            var movimientos = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId).ToListAsync();
            Assert.Single(movimientos);
        }
    }
}
