using Hangfire;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Pedidos
{
    /// <summary>
    /// Tests del job de Hangfire que cancela pedidos pendientes de pago vencidos (24h).
    /// </summary>
    public class PedidoVencimientoServiceTests
    {
        [Fact]
        public async Task CancelarPedidosVencidos_PedidoSinPagarMasDe24h_LoCancela()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estadoPago: EstadoPago.Pendiente,
                fechaPedido: DateTime.Now.AddHours(-25)); // > TiempoMaximoPagoPendiente (24h)
            var sut = Sut.PedidoVencimiento(ctx);

            var cantidadCancelados = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(1, cantidadCancelados);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
            Assert.NotNull(pedidoDb.FechaCancelado);
        }

        [Fact]
        public async Task CancelarPedidosVencidos_PedidoReembolsado_MantieneEstadoPagoReembolsado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estadoPago: EstadoPago.Reembolsado,
                fechaPedido: DateTime.Now.AddHours(-25));
            var sut = Sut.PedidoVencimiento(ctx);

            var cantidadCancelados = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(1, cantidadCancelados);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Reembolsado, pedidoDb.EstadoPago); // no se pisa con Rechazado
        }

        [Fact]
        public async Task CancelarPedidosVencidos_PedidoAprobado_NoLoCancela()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                fechaPedido: DateTime.Now.AddHours(-25));
            var sut = Sut.PedidoVencimiento(ctx);

            var cantidadCancelados = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(0, cantidadCancelados);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.EnPreparacion, pedidoDb.Estado); // intacto
        }

        [Fact]
        public async Task CancelarPedidosVencidos_MixSoloCancelaVencidos()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 10);

            var vencido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                fechaPedido: DateTime.Now.AddHours(-25));
            var reciente = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                fechaPedido: DateTime.Now.AddHours(-2));
            var aprobado = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                fechaPedido: DateTime.Now.AddHours(-25));
            var sut = Sut.PedidoVencimiento(ctx);

            var cantidadCancelados = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(1, cantidadCancelados);

            using var verify = db.CreateContext();
            Assert.Equal(EstadoPedido.Cancelado,
                (await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == vencido.PedidoId)).Estado);
            Assert.Equal(EstadoPedido.Nuevo,
                (await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == reciente.PedidoId)).Estado);
            Assert.Equal(EstadoPedido.EnPreparacion,
                (await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == aprobado.PedidoId)).Estado);
        }

        [Fact]
        public async Task CancelarPedidosVencidos_DejaFilaDeAuditoriaDeSistema()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext(); // sin sesión: job de Hangfire
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                fechaPedido: DateTime.Now.AddHours(-25));
            var sut = Sut.PedidoVencimiento(ctx);

            await sut.CancelarPedidosVencidosAsync();

            using var verify = db.CreateContext();
            var fila = Assert.Single(await verify.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == "Pedido"
                    && a.EntidadId == pedido.PedidoId.ToString()
                    && a.Accion == "Sistema: Canceló Pedido por vencimiento")
                .ToListAsync());

            Assert.Null(fila.UsuarioId);
            Assert.Contains("\"EstadoPago\":\"Pendiente\"", fila.DatosAnteriores);
            Assert.Contains("\"Estado\":\"Cancelado\"", fila.DatosNuevos);
            Assert.Contains("\"EstadoPago\":\"Rechazado\"", fila.DatosNuevos);
        }

        // ------------------------------------------------------------------
        // Vencimiento con gift card: solo el ganador del claim devuelve el saldo
        // ------------------------------------------------------------------

        private static int EmailsDe(string metodo)
            => JobStorage.Current.GetMonitoringApi()
                .EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == metodo);

        [Fact]
        public async Task CancelarPedidosVencidos_ConGiftCard_RevierteSaldoUnaSolaVezYNoEncolaEvento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 9000m);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estadoPago: EstadoPago.Pendiente, fechaPedido: DateTime.Now.AddHours(-25),
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.PedidoVencimiento(ctx);

            var primera = await sut.CancelarPedidosVencidosAsync();
            var segunda = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(1, primera);
            Assert.Equal(0, segunda); // el pedido ya quedó cancelado: no vuelve a ser candidato

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);

            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(9100m, tarjetaDb.Saldo); // una sola reversión, no 9200
            var reversion = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Reversion, reversion.Tipo);
            Assert.Equal(100m, reversion.Monto);
            Assert.Equal(pedido.PedidoId, reversion.PedidoId);
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CancelarPedidosVencidos_ConGiftCardAnulada_CreaNuevaYEncolaEmail()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Anulada, destinatarioEmail: "ana@test.local");
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estadoPago: EstadoPago.Pendiente, fechaPedido: DateTime.Now.AddHours(-25),
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.PedidoVencimiento(ctx);
            var antes = EmailsDe("EnviarTarjetaRegaloAsync");

            var cancelados = await sut.CancelarPedidosVencidosAsync();

            Assert.Equal(1, cancelados);
            Assert.Equal(antes + 1, EmailsDe("EnviarTarjetaRegaloAsync"));

            using var verify = db.CreateContext();
            var original = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(EstadoTarjetaRegalo.Anulada, original.Estado);
            var nueva = await verify.TarjetasRegalo.AsNoTracking()
                .SingleAsync(t => t.TarjetaRegaloId != tarjeta.TarjetaRegaloId);
            Assert.Equal(100m, nueva.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, nueva.Estado);
            Assert.Equal("ana@test.local", nueva.DestinatarioEmail);
            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, movimiento.Tipo);
            Assert.Equal(nueva.TarjetaRegaloId, movimiento.TarjetaRegaloId);
            Assert.Equal(pedido.PedidoId, movimiento.PedidoId);
        }
    }
}
