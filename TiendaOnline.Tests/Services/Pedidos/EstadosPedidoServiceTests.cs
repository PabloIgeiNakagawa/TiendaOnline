using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Tests.TestSupport;
using Hangfire;

namespace TiendaOnline.Tests.Services.Pedidos
{
    /// <summary>
    /// Tests de la máquina de estados de Pedido (Enviado / Entregado / Cancelado):
    /// transiciones inválidas y devolución de stock con movimiento CancelacionPedido.
    /// </summary>
    public class EstadosPedidoServiceTests
    {
        [Fact]
        public async Task PedidoEnviado_DesdeNuevo_LanzaExcepcion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Nuevo); // solo se puede enviar desde EnPreparacion
            var sut = Sut.EstadosPedido(ctx);

            await Assert.ThrowsAsync<PedidoNoCancelableException>(() => sut.PedidoEnviadoAsync(pedido.PedidoId));

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Nuevo, pedidoDb.Estado);
        }

        [Fact]
        public async Task PedidoEntregado_DesdeEnPreparacion_LanzaExcepcion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion); // solo se puede entregar desde Enviado
            var sut = Sut.EstadosPedido(ctx);

            await Assert.ThrowsAsync<PedidoNoCancelableException>(() => sut.PedidoEntregadoAsync(pedido.PedidoId));
        }

        [Fact]
        public async Task PedidoEntregado_DesdeEnviado_MarcaEstadoYFechaEntrega()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Enviado);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEntregadoAsync(pedido.PedidoId); // no debe lanzar

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Entregado, pedidoDb.Estado);
            Assert.NotNull(pedidoDb.FechaEntrega);
        }

        [Fact]
        public async Task PedidoEntregado_DesdeEnviado_EncolaAvisoAlCliente()
        {
            // Al entregar, el cliente recibe el "Tu pedido fue entregado" por
            // Hangfire: la cola de email crece en exactamente uno y el job
            // apunta al caso de uso del aviso de entrega.
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Enviado);
            var sut = Sut.EstadosPedido(ctx);

            var api = JobStorage.Current.GetMonitoringApi();

            // Delta contando SOLO los jobs de este aviso: otros tests encolan
            // otros emails en paralelo, la cola entera no es un contador estable.
            int jobsDeEntrega() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarEmailPedidoEntregadoAsync");
            var antes = jobsDeEntrega();

            await sut.PedidoEntregadoAsync(pedido.PedidoId);

            Assert.Equal(antes + 1, jobsDeEntrega());
        }

        [Fact]
        public async Task PedidoCancelado_DePedidoAprobado_DevuelveStock_MarcaReembolsado_YAvisaAlCliente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 3,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.EstadosPedido(ctx);

            var api = JobStorage.Current.GetMonitoringApi();
            int avisosDeReembolso() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarEmailPagoReembolsadoAsync");
            var antes = avisosDeReembolso();

            var quedoReembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId); // no debe lanzar

            Assert.True(quedoReembolsado); // estaba cobrado: el dinero se devolvió
            Assert.Equal(antes + 1, avisosDeReembolso()); // el cliente recibe el aviso de reembolso

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(13, stock); // 10 + 3 devueltos

            var movimiento = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId)
                .SingleAsync();
            Assert.Equal(TipoMovimiento.CancelacionPedido, movimiento.Tipo);
            Assert.Equal(3, movimiento.Cantidad);

            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            // El dinero entró y salió: no es "Rechazado" (ese miente y borra el
            // pedido de los reportes que cuentan por Aprobado)
            Assert.Equal(EstadoPago.Reembolsado, pedidoDb.EstadoPago);
        }

        [Fact]
        public async Task PedidoCancelado_SinPagar_NoDevuelveStock()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 3,
                estado: EstadoPedido.Nuevo, estadoPago: EstadoPago.Pendiente);
            var sut = Sut.EstadosPedido(ctx);

            var api = JobStorage.Current.GetMonitoringApi();
            int avisosDeReembolso() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarEmailPagoReembolsadoAsync");
            var antes = avisosDeReembolso();

            var quedoReembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.False(quedoReembolsado); // nunca se cobró
            Assert.Equal(antes, avisosDeReembolso()); // sin plata devuelta no va aviso de reembolso

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(10, stock); // nunca se reservó stock (no estaba pagado)

            var movimientos = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId)
                .ToListAsync();
            Assert.Empty(movimientos);

            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            // Un pago pendiente que muere queda rechazado (el reembolso es de plata cobrada)
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);
        }

        [Fact]
        public async Task PedidoEnviado_DobleClick_ElSegundoLanzaConElEstadoReal()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEnviadoAsync(pedido.PedidoId); // el primero gana el claim

            // El segundo pierde el claim y corta con el estado que el ganador dejó
            var ex = await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.PedidoEnviadoAsync(pedido.PedidoId));
            Assert.Contains("Enviado", ex.Message);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Enviado, pedidoDb.Estado); // una sola transición
        }

        [Fact]
        public async Task PedidoEnviado_DejaFilaDeAuditoriaConUsuarioYEstados()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion);
            var sut = Sut.EstadosPedido(ctx, usuario.UsuarioId);

            await sut.PedidoEnviadoAsync(pedido.PedidoId);

            using var verify = db.CreateContext();
            var fila = Assert.Single(await verify.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == "Pedido"
                    && a.EntidadId == pedido.PedidoId.ToString()
                    && a.Accion == "Envió Pedido")
                .ToListAsync());

            Assert.Equal(usuario.UsuarioId, fila.UsuarioId);
            Assert.Contains("\"Estado\":\"EnPreparacion\"", fila.DatosAnteriores);
            Assert.Contains("\"Estado\":\"Enviado\"", fila.DatosNuevos);
            Assert.Contains("\"FechaEnvio\"", fila.DatosNuevos);
        }

        [Fact]
        public async Task PedidoEntregado_DejaFilaDeAuditoriaConUsuarioYEstados()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Enviado);
            var sut = Sut.EstadosPedido(ctx, usuario.UsuarioId);

            await sut.PedidoEntregadoAsync(pedido.PedidoId);

            using var verify = db.CreateContext();
            var fila = Assert.Single(await verify.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == "Pedido"
                    && a.EntidadId == pedido.PedidoId.ToString()
                    && a.Accion == "Entregó Pedido")
                .ToListAsync());

            Assert.Equal(usuario.UsuarioId, fila.UsuarioId);
            Assert.Contains("\"Estado\":\"Enviado\"", fila.DatosAnteriores);
            Assert.Contains("\"Estado\":\"Entregado\"", fila.DatosNuevos);
            Assert.Contains("\"FechaEntrega\"", fila.DatosNuevos);
        }

        [Fact]
        public async Task PedidoEnviado_DobleClick_DejaUnaSolaFilaDeAuditoria()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.EnPreparacion);
            var sut = Sut.EstadosPedido(ctx, usuario.UsuarioId);

            await sut.PedidoEnviadoAsync(pedido.PedidoId);
            await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.PedidoEnviadoAsync(pedido.PedidoId));

            using var verify = db.CreateContext();
            var filas = await verify.Auditorias.AsNoTracking()
                .Where(a => a.TablaAfectada == "Pedido"
                    && a.EntidadId == pedido.PedidoId.ToString()
                    && a.Accion == "Envió Pedido")
                .ToListAsync();
            Assert.Single(filas); // el que pierde el claim no escribe auditoría
        }

        [Fact]
        public async Task PedidoEntregado_DobleClick_EncolaElAvisoUnaSolaVez()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Enviado);
            var sut = Sut.EstadosPedido(ctx);

            var api = JobStorage.Current.GetMonitoringApi();
            int avisosDeEntrega() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarEmailPedidoEntregadoAsync");
            var antes = avisosDeEntrega();

            await sut.PedidoEntregadoAsync(pedido.PedidoId);
            Assert.Equal(antes + 1, avisosDeEntrega()); // el ganador del claim encola

            // El doble click pierde el claim: corta amable y no repite el aviso
            await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.PedidoEntregadoAsync(pedido.PedidoId));
            Assert.Equal(antes + 1, avisosDeEntrega());
        }

        [Fact]
        public async Task PedidoCancelado_YaCancelado_LanzaExcepcion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Cancelado);
            var sut = Sut.EstadosPedido(ctx);

            await Assert.ThrowsAsync<PedidoNoCancelableException>(() => sut.PedidoCanceladoAsync(pedido.PedidoId));
        }

        [Fact]
        public async Task PedidoCancelado_DobleCancelacion_DevuelveElStockUnaSolaVez()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 3,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoCanceladoAsync(pedido.PedidoId);

            await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.PedidoCanceladoAsync(pedido.PedidoId));

            using var verify = db.CreateContext();
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(13, stock); // 10 + 3 devueltos una sola vez (no 16)

            var movimientos = await verify.MovimientosStock
                .Where(m => m.PedidoId == pedido.PedidoId && m.Tipo == TipoMovimiento.CancelacionPedido)
                .ToListAsync();
            Assert.Single(movimientos);
        }

        [Fact]
        public async Task PedidoEntregadoPorRepartidor_AsignadoAEl_Entrega()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var repartidor = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado, repartidorId: repartidor.UsuarioId);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEntregadoPorRepartidorAsync(pedido.PedidoId, repartidor.UsuarioId);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Entregado, pedidoDb.Estado);
            Assert.Equal(repartidor.UsuarioId, pedidoDb.RepartidorId);
        }

        [Fact]
        public async Task PedidoEntregadoPorRepartidor_AsignadoAOtro_LanzaYNoCambiaElEstado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var repartidor = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var otro = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado, repartidorId: repartidor.UsuarioId);
            var sut = Sut.EstadosPedido(ctx);

            await Assert.ThrowsAsync<PedidoNoAsignableException>(
                () => sut.PedidoEntregadoPorRepartidorAsync(pedido.PedidoId, otro.UsuarioId));

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Enviado, pedidoDb.Estado);
            Assert.Equal(repartidor.UsuarioId, pedidoDb.RepartidorId);
        }

        [Fact]
        public async Task PedidoEntregadoPorRepartidor_SinAsignar_LoTomaYEntrega()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var repartidor = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEntregadoPorRepartidorAsync(pedido.PedidoId, repartidor.UsuarioId);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Entregado, pedidoDb.Estado);
            Assert.Equal(repartidor.UsuarioId, pedidoDb.RepartidorId);
        }

        [Fact]
        public async Task PedidoEntregadoPorRepartidor_UltimaEntrega_BorraLaUbicacion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var repartidor = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado, repartidorId: repartidor.UsuarioId);
            ctx.UbicacionesRepartidor.Add(new UbicacionRepartidor
            {
                UsuarioId = repartidor.UsuarioId,
                Latitud = -34.60,
                Longitud = -58.38
            });
            ctx.SaveChanges();
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEntregadoPorRepartidorAsync(pedido.PedidoId, repartidor.UsuarioId);

            using var verify = db.CreateContext();
            Assert.False(await verify.UbicacionesRepartidor.AnyAsync());
        }

        [Fact]
        public async Task PedidoEntregadoPorRepartidor_ConOtraEntregaEnCurso_ConservaLaUbicacion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var repartidor = TestDatabase.SeedUsuario(ctx, rol: Rol.Repartidor);
            var producto = TestDatabase.SeedProducto(ctx);
            var primero = TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado, repartidorId: repartidor.UsuarioId);
            TestDatabase.SeedPedido(ctx, usuario, producto, 1,
                estado: EstadoPedido.Enviado, repartidorId: repartidor.UsuarioId);
            ctx.UbicacionesRepartidor.Add(new UbicacionRepartidor
            {
                UsuarioId = repartidor.UsuarioId,
                Latitud = -34.60,
                Longitud = -58.38
            });
            ctx.SaveChanges();
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoEntregadoPorRepartidorAsync(primero.PedidoId, repartidor.UsuarioId);

            using var verify = db.CreateContext();
            Assert.True(await verify.UbicacionesRepartidor.AnyAsync()); // todavía hay una entrega en curso
        }

        // ------------------------------------------------------------------
        // Cancelación con gift card: devuelve el saldo y emite el reembolso
        // ------------------------------------------------------------------

        private static int EmailsDe(string metodo)
            => JobStorage.Current.GetMonitoringApi()
                .EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == metodo);

        [Fact]
        public async Task PedidoCancelado_CobradoConGiftCard_RevierteSaldoYEncolaReembolsoConMontoGift()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 9000m);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.EstadosPedido(ctx);
            var antes = EmailsDe("EnviarEmailPagoReembolsadoAsync");

            var quedoReembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.True(quedoReembolsado);
            Assert.Equal(antes + 1, EmailsDe("EnviarEmailPagoReembolsadoAsync"));

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Reembolsado, pedidoDb.EstadoPago);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock);

            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(9100m, tarjetaDb.Saldo);
            var reversion = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Reversion, reversion.Tipo);
            Assert.Equal(100m, reversion.Monto);
            Assert.Equal(9100m, reversion.SaldoResultante);
            Assert.Equal(pedido.PedidoId, reversion.PedidoId);

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoReembolsado, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(EventosTesoreria.MotivoCancelacion, raiz.GetProperty("motivo").GetString());
            Assert.Equal(100m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
        }

        [Fact]
        public async Task PedidoCancelado_CobradoConGiftCard_DobleClickRevierteUnaVez()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 9000m);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.EstadosPedido(ctx);

            await sut.PedidoCanceladoAsync(pedido.PedidoId);

            await Assert.ThrowsAsync<PedidoNoCancelableException>(
                () => sut.PedidoCanceladoAsync(pedido.PedidoId));

            using var verify = db.CreateContext();
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(9100m, tarjetaDb.Saldo); // no 9200
            var reversiones = await verify.MovimientosTarjetaRegalo.AsNoTracking()
                .Where(m => m.Tipo == TipoMovimientoTarjetaRegalo.Reversion).ToListAsync();
            Assert.Single(reversiones);
            Assert.Single(await verify.EventosOutbox.AsNoTracking().ToListAsync());
        }

        [Fact]
        public async Task PedidoCancelado_CobradoConGiftCardAnulada_CreaNuevaYEncolaEmail()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 3);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Anulada, destinatarioNombre: "Ana",
                destinatarioEmail: "ana@test.local", mensaje: "Para vos");
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.EstadosPedido(ctx);
            var antes = EmailsDe("EnviarTarjetaRegaloAsync");

            var quedoReembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.True(quedoReembolsado);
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
            Assert.Equal("Para vos", nueva.Mensaje);
            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, movimiento.Tipo);
            Assert.Equal(nueva.TarjetaRegaloId, movimiento.TarjetaRegaloId);
            Assert.Equal(pedido.PedidoId, movimiento.PedidoId);
        }

        [Fact]
        public async Task PedidoCancelado_SinPagarConGiftCard_RevierteSaldoSinEventoNiEmailReembolso()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 9000m);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 1,
                estado: EstadoPedido.Nuevo, estadoPago: EstadoPago.Pendiente,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 100m);
            var sut = Sut.EstadosPedido(ctx);
            var antes = EmailsDe("EnviarEmailPagoReembolsadoAsync");

            var quedoReembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.False(quedoReembolsado);
            Assert.Equal(antes, EmailsDe("EnviarEmailPagoReembolsadoAsync"));

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pedido.PedidoId);
            Assert.Equal(EstadoPedido.Cancelado, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Rechazado, pedidoDb.EstadoPago);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(10, stock);
            Assert.False(await verify.MovimientosStock.AnyAsync());

            // La gift card se debitó al crear el pedido: cancelar sin pagar igual la devuelve.
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(9100m, tarjetaDb.Saldo);
            var reversion = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Reversion, reversion.Tipo);
            Assert.Equal(pedido.PedidoId, reversion.PedidoId);
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }
    }
}
