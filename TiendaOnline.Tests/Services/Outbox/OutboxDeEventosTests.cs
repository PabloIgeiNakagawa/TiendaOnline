using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Outbox
{
    /// <summary>
    /// Eventos que la tienda deja para Tesorería: se encolan en la misma
    /// transacción que el movimiento de dinero. Se aserta el payload completo
    /// (monto, subtotal, envío, método) porque es el contrato que alimenta los
    /// asientos del ledger.
    /// </summary>
    public class OutboxDeEventosTests
    {
        private static InfoPagoDto Info(int pedidoId, string estado, decimal monto, string transaccion = "tx-1")
            => new() { PedidoId = pedidoId, Estado = estado, MontoPagado = monto, TransaccionId = transaccion };

        [Fact]
        public async Task ConfirmarPago_Aprobado_EncolaPagoAprobadoConMontosYMetodo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 250m));

            Assert.True(resultado.Confirmado);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoAprobado, evento.Tipo);
            Assert.Null(evento.PublicadoEn);
            Assert.Equal(0, evento.Intentos);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(pedido.PedidoId, raiz.GetProperty("pedidoId").GetInt32());
            Assert.Equal("MercadoPago", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("subtotal").GetDecimal());
            Assert.Equal(50m, raiz.GetProperty("costoEnvio").GetDecimal());
            Assert.Equal("tx-1", raiz.GetProperty("transaccionPagoId").GetString());
        }

        [Fact]
        public async Task ConfirmarPago_YaAprobado_NoEncolaOtroEvento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            Assert.Equal(MotivoPago.YaConfirmado, resultado.Motivo);

            using var verify = db.CreateContext();
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task ConfirmarPago_ReembolsoMp_EncolaPagoReembolsado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.ConfirmacionPago(ctx);

            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "refunded", 250m, "tx-refund"));

            Assert.True(resultado.Confirmado);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoReembolsado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(pedido.PedidoId, raiz.GetProperty("pedidoId").GetInt32());
            Assert.Equal("MercadoPago", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(EventosTesoreria.MotivoDevolucionMp, raiz.GetProperty("motivo").GetString());
        }

        [Fact]
        public async Task AprobarTransferencia_EncolaPagoAprobadoConMetodoTransferencia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                metodoPago: MetodoPago.Transferencia,
                comprobanteUrl: "https://res.cloudinary.com/demo/Comprobantes/Pedido-1.jpg");
            var sut = Sut.GestionTransferencia(ctx);

            await sut.AprobarPagoTransferenciaAsync(pedido.PedidoId);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoAprobado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal("Transferencia", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("subtotal").GetDecimal());
            Assert.Equal(50m, raiz.GetProperty("costoEnvio").GetDecimal());
        }

        [Fact]
        public async Task CancelarPedidoCobrado_EncolaPagoReembolsadoPorCancelacion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado);
            var sut = Sut.EstadosPedido(ctx);

            var reembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.True(reembolsado);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoReembolsado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(EventosTesoreria.MotivoCancelacion, raiz.GetProperty("motivo").GetString());
        }

        [Fact]
        public async Task CancelarPedidoNoCobrado_NoEncolaEvento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.EstadosPedido(ctx);

            var reembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.False(reembolsado);
            using var verify = db.CreateContext();
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CancelarPedidoYaReembolsadoPorMp_NoEncolaUnSegundoReembolso()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Reembolsado);
            var sut = Sut.EstadosPedido(ctx);

            var devolvioStock = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            // El stock vuelve igual, pero el dinero ya había vuelto por MP:
            // el evento de reembolso lo emitió el webhook, no esta cancelación.
            Assert.True(devolvioStock);
            using var verify = db.CreateContext();
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearPedido_CoberturaTotalGiftCard_EncolaPagoAprobadoTarjetaRegalo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 200m);
            var sut = Sut.CreacionPedido(ctx);

            var pago = await sut.CrearPedidoYPrepararPagoAsync(new CrearPedidoDto
            {
                UsuarioId = usuario.UsuarioId,
                MetodoPago = MetodoPago.MercadoPago,
                CodigoTarjetaRegalo = tarjeta.Codigo,
                Items = new List<CrearPedidoDetalleDto>
                {
                    new() { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 1m }
                }
            });

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoAprobado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(pago.PedidoId, raiz.GetProperty("pedidoId").GetInt32());
            // Cobertura total: no pasó por pasarela, el método lo define el canje.
            Assert.Equal("TarjetaRegalo", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(200m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("subtotal").GetDecimal());
            Assert.Equal(0m, raiz.GetProperty("costoEnvio").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("transaccionPagoId").ValueKind);
        }

        [Fact]
        public async Task ConfirmarPago_ConGiftCardParcial_EncolaMontoConTarjetaRegalo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50m);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 50m);
            var sut = Sut.ConfirmacionPago(ctx);

            // La pasarela cobra el neto: 250 de total menos 50 de la tarjeta.
            var resultado = await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            Assert.True(resultado.Confirmado);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoAprobado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal("MercadoPago", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(50m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
        }

        [Fact]
        public async Task CancelarPedidoCobradoParcial_EncolaReembolsoConMontoConTarjetaRegalo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50m, saldo: 0m,
                estado: EstadoTarjetaRegalo.Agotada);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2, costoEnvio: 50m,
                estado: EstadoPedido.EnPreparacion, estadoPago: EstadoPago.Aprobado,
                tarjetaRegaloId: tarjeta.TarjetaRegaloId, montoConTarjetaRegalo: 50m);
            var sut = Sut.EstadosPedido(ctx);

            var reembolsado = await sut.PedidoCanceladoAsync(pedido.PedidoId);

            Assert.True(reembolsado);

            using var verify = db.CreateContext();
            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoReembolsado, evento.Tipo);

            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(50m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
            Assert.Equal(EventosTesoreria.MotivoCancelacion, raiz.GetProperty("motivo").GetString());
        }

        [Fact]
        public async Task Outbox_NoGeneraFilaDeAuditoria()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 5);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, cantidad: 2);
            var sut = Sut.ConfirmacionPago(ctx);

            await sut.ConfirmarPagoAsync(Info(pedido.PedidoId, "approved", 200m));

            using var verify = db.CreateContext();
            Assert.False(await verify.Auditorias.AnyAsync(a => a.TablaAfectada == nameof(EventoOutbox)));
        }
    }
}
