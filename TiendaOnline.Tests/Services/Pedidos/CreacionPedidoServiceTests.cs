using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Services.Ofertas;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Pedidos
{
    /// <summary>
    /// Tests de CrearPedidoYPrepararPagoAsync: consolidación de items,
    /// reglas de precio (recalcular en servidor no confiar en el cliente) y rollback.
    /// </summary>
    public class CreacionPedidoServiceTests
    {
        private static CrearPedidoDto Dto(int usuarioId, MetodoPago metodoPago, params CrearPedidoDetalleDto[] items)
            => new() { UsuarioId = usuarioId, MetodoPago = metodoPago, Items = items.ToList() };

        [Fact]
        public async Task CrearPedido_SinItems_LanzaExcepcion()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.CreacionPedido(ctx);

            await Assert.ThrowsAsync<PedidoNoValidoException>(
                () => sut.CrearPedidoYPrepararPagoAsync(Dto(1, MetodoPago.MercadoPago)));
        }

        [Fact]
        public async Task CrearPedido_ProductoInexistente_LanzaExcepcion_YNoPersiste()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var sut = Sut.CreacionPedido(ctx);

            await Assert.ThrowsAsync<ProductoNoEncontradoException>(
                () => sut.CrearPedidoYPrepararPagoAsync(Dto(
                    usuario.UsuarioId, MetodoPago.MercadoPago,
                    new CrearPedidoDetalleDto { ProductoId = 99999, Cantidad = 1, PrecioUnitario = 10m })));

            using var verify = db.CreateContext();
            Assert.Equal(0, await verify.Pedidos.CountAsync());
        }

        [Fact]
        public async Task CrearPedido_ItemsDuplicados_AgrupaPorProducto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var sut = Sut.CreacionPedido(ctx);

            var pago = await sut.CrearPedidoYPrepararPagoAsync(Dto(
                usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 100m },
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 100m }));

            Assert.NotEqual(0, pago.PedidoId);

            using var verify = db.CreateContext();
            var detalles = await verify.DetallesPedido
                .Where(dp => dp.PedidoId == pago.PedidoId)
                .ToListAsync();
            var detalleUnico = Assert.Single(detalles);
            Assert.Equal(3, detalleUnico.Cantidad); // 1 + 2 agrupados
        }

        [Fact]
        public async Task CrearPedido_TomaPrecioDesdeBaseDeDatos_NoDelDto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10); // precio real en BD
            var sut = Sut.CreacionPedido(ctx);

            // El cliente envía un precio manipulado (manipulación del carrito)
            var pago = await sut.CrearPedidoYPrepararPagoAsync(Dto(
                usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 0.01m }));

            using var verify = db.CreateContext();
            var detalle = await verify.DetallesPedido.FirstAsync(dp => dp.PedidoId == pago.PedidoId);
            Assert.Equal(100m, detalle.PrecioUnitario); // el sistema recalcula desde Producto en BD
        }

        [Fact]
        public async Task CrearPedido_ConOfertaVigente_SnapshotConPrecioOferta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            TestDatabase.SeedOferta(ctx, producto, precioOferta: 79.9m);
            var sut = Sut.CreacionPedido(ctx, ofertas: new OfertaQueryService(ctx)); // resolver real sobre la DB de test

            var pago = await sut.CrearPedidoYPrepararPagoAsync(Dto(
                usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 0.01m }));

            using var verify = db.CreateContext();
            var detalle = await verify.DetallesPedido.FirstAsync(dp => dp.PedidoId == pago.PedidoId);
            Assert.Equal(79.9m, detalle.PrecioUnitario); // efectivo = oferta vigente (ni lista ni precio del cliente)
        }

        [Fact]
        public async Task CrearPedido_ConOfertaExpirada_SnapshotConPrecioLista()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            TestDatabase.SeedOferta(ctx, producto, precioOferta: 40m,
                inicio: DateTime.Now.AddDays(-5), fin: DateTime.Now.AddDays(-1)); // expirada: no aplica
            var sut = Sut.CreacionPedido(ctx, ofertas: new OfertaQueryService(ctx));

            var pago = await sut.CrearPedidoYPrepararPagoAsync(Dto(
                usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 0.01m }));

            using var verify = db.CreateContext();
            var detalle = await verify.DetallesPedido.FirstAsync(dp => dp.PedidoId == pago.PedidoId);
            Assert.Equal(100m, detalle.PrecioUnitario); // oferta expirada → precio de lista
        }

        [Fact]
        public async Task CrearPedido_ConEnvioADomicilio_DevuelveElCostoDeEnvioParaLaPreferencia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var sut = Sut.CreacionPedido(ctx);

            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 100m });
            dto.EsEnvioADomicilio = true;
            dto.CostoEnvio = 50m;

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(50m, pedidoDb.CostoEnvio);
            Assert.True(pedidoDb.EsEnvioADomicilio);
            Assert.Equal(50m, pago.CostoEnvio); // el costo viaja a la preferencia para el ítem "Envío"
        }

        [Fact]
        public async Task CrearPedido_NoEncolaLaConfirmacion_LaDecideElCheckout()
        {
            // La creación puede compensarse después (falla la preferencia de pago):
            // el aviso al cliente se encola recién cuando el checkout cierra el flujo.
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var sut = Sut.CreacionPedido(ctx);

            var api = JobStorage.Current.GetMonitoringApi();
            int confirmaciones() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarConfirmacionPedidoAsync");
            var antes = confirmaciones();

            await sut.CrearPedidoYPrepararPagoAsync(Dto(
                usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 100m }));

            Assert.Equal(antes, confirmaciones());
        }

        [Fact]
        public async Task EncolarConfirmacionPedido_EncolaElAvisoConElTotalDelPedido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var sut = Sut.CreacionPedido(ctx);

            var dto = Dto(usuario.UsuarioId, MetodoPago.Transferencia,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 100m });
            dto.CostoEnvio = 50m;
            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            var api = JobStorage.Current.GetMonitoringApi();
            int confirmaciones() => api.EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarConfirmacionPedidoAsync");
            var antes = confirmaciones();

            sut.EncolarConfirmacionPedido(pago);

            Assert.Equal(antes + 1, confirmaciones());

            var job = api.EnqueuedJobs("default", 0, int.MaxValue)
                .Single(j => j.Value.Job.Method.Name == "EnviarConfirmacionPedidoAsync").Value.Job;
            Assert.Equal(usuario.Email, job.Args[0]);
            Assert.Equal(usuario.Nombre, job.Args[1]);
            Assert.Equal(pago.PedidoId, Convert.ToInt32(job.Args[2]));
            Assert.Equal(250m, Convert.ToDecimal(job.Args[3])); // 2 × 100 + 50 de envío
        }

        // ------------------------------------------------------------------
        // Gift card: canje parcial, cobertura total y rollback
        // ------------------------------------------------------------------

        [Fact]
        public async Task CrearPedido_ConGiftCardParcial_CanjeaSaldoYDejaPedidoPendiente()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 40m);
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 1m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            Assert.Equal(40m, pago.MontoConTarjetaRegalo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(EstadoPedido.Nuevo, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Pendiente, pedidoDb.EstadoPago);
            Assert.Equal(MetodoPago.MercadoPago, pedidoDb.MetodoPago);
            Assert.Equal(tarjeta.TarjetaRegaloId, pedidoDb.TarjetaRegaloId);
            Assert.Equal(40m, pedidoDb.MontoConTarjetaRegalo);

            // El saldo se debitó y quedó el movimiento; no se reserva stock ni se
            // encola evento: el remanente lo cobra la pasarela o la transferencia.
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(0m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Agotada, tarjetaDb.Estado);

            var movimiento = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Canje, movimiento.Tipo);
            Assert.Equal(40m, movimiento.Monto);
            Assert.Equal(0m, movimiento.SaldoResultante);
            Assert.Equal(pedidoDb.PedidoId, movimiento.PedidoId);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(10, stock);
            Assert.False(await verify.MovimientosStock.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearPedido_CoberturaTotalConGiftCard_NacePagadoReservaStockYEncolaPagoAprobado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 250m);
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 1m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;
            dto.EsEnvioADomicilio = true;
            dto.CostoEnvio = 50m;

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            Assert.Equal(50m, pago.CostoEnvio);
            Assert.Equal(250m, pago.MontoConTarjetaRegalo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(EstadoPedido.EnPreparacion, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
            Assert.Equal(MetodoPago.TarjetaRegalo, pedidoDb.MetodoPago);
            Assert.NotNull(pedidoDb.FechaEnPreparacion);
            Assert.Equal(250m, pedidoDb.MontoConTarjetaRegalo);
            Assert.Null(pedidoDb.TransaccionPagoId);

            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(8, stock);
            var movimientoStock = await verify.MovimientosStock.AsNoTracking()
                .SingleAsync(m => m.PedidoId == pago.PedidoId);
            Assert.Equal(TipoMovimiento.SalidaVenta, movimientoStock.Tipo);
            Assert.Equal(-2, movimientoStock.Cantidad);

            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(0m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Agotada, tarjetaDb.Estado);
            var canje = await verify.MovimientosTarjetaRegalo.AsNoTracking().SingleAsync();
            Assert.Equal(TipoMovimientoTarjetaRegalo.Canje, canje.Tipo);
            Assert.Equal(250m, canje.Monto);
            Assert.Equal(pedidoDb.PedidoId, canje.PedidoId);

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Equal(EventosTesoreria.PagoAprobado, evento.Tipo);
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(pedidoDb.PedidoId, raiz.GetProperty("pedidoId").GetInt32());
            Assert.Equal("TarjetaRegalo", raiz.GetProperty("metodoPago").GetString());
            Assert.Equal(250m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("subtotal").GetDecimal());
            Assert.Equal(50m, raiz.GetProperty("costoEnvio").GetDecimal());
            Assert.Equal(250m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("transaccionPagoId").ValueKind);
        }

        [Fact]
        public async Task CrearPedido_GiftParcialConEnvio_AplicaElMinimoEntreSaldoYTotal()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 120m);
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.Transferencia,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 100m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;
            dto.CostoEnvio = 50m; // total 150 > saldo 120: canje parcial

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            Assert.Equal(120m, pago.MontoConTarjetaRegalo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(EstadoPedido.Nuevo, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Pendiente, pedidoDb.EstadoPago);
            Assert.Equal(MetodoPago.Transferencia, pedidoDb.MetodoPago);
            Assert.Equal(120m, pedidoDb.MontoConTarjetaRegalo);

            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(0m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Agotada, tarjetaDb.Estado);
            Assert.False(await verify.MovimientosStock.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearPedido_ConOfertaYEnvio_ElCanjeTotalUsaElPrecioEfectivo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            TestDatabase.SeedOferta(ctx, producto, precioOferta: 80m);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 300m);
            var sut = Sut.CreacionPedido(ctx, ofertas: new OfertaQueryService(ctx)); // oferta real sobre la DB
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 1m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;
            dto.CostoEnvio = 40m; // total = 2×80 + 40 = 200

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            Assert.Equal(200m, pago.MontoConTarjetaRegalo);

            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(EstadoPedido.EnPreparacion, pedidoDb.Estado);
            Assert.Equal(EstadoPago.Aprobado, pedidoDb.EstadoPago);
            Assert.Equal(MetodoPago.TarjetaRegalo, pedidoDb.MetodoPago);

            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(100m, tarjetaDb.Saldo); // 300 - 200
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);

            var evento = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(200m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(160m, raiz.GetProperty("subtotal").GetDecimal());
            Assert.Equal(40m, raiz.GetProperty("costoEnvio").GetDecimal());
            Assert.Equal(200m, raiz.GetProperty("montoConTarjetaRegalo").GetDecimal());
        }

        [Fact]
        public async Task CrearPedido_CodigoConMinusculasYEspacios_SeNormaliza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 10m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10m);
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 10m });
            dto.CodigoTarjetaRegalo = $"  {tarjeta.Codigo.ToLowerInvariant()}  ";

            var pago = await sut.CrearPedidoYPrepararPagoAsync(dto);

            Assert.Equal(10m, pago.MontoConTarjetaRegalo);
            using var verify = db.CreateContext();
            var pedidoDb = await verify.Pedidos.AsNoTracking().FirstAsync(p => p.PedidoId == pago.PedidoId);
            Assert.Equal(tarjeta.TarjetaRegaloId, pedidoDb.TarjetaRegaloId);
        }

        [Theory]
        [InlineData("malformado")]
        [InlineData("inexistente")]
        [InlineData("vencida")]
        [InlineData("anulada")]
        [InlineData("agotada")]
        public async Task CrearPedido_GiftCardNoDisponible_LanzaYNoPersisteNiDebita(string escenario)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 10);
            var codigo = escenario switch
            {
                "malformado" => "no-es-un-codigo",
                "inexistente" => "TS-AAAA-BBBB-CCCC",
                "vencida" => TestDatabase.SeedTarjetaRegalo(ctx, fechaVencimiento: DateTime.Now.AddDays(-1)).Codigo,
                "anulada" => TestDatabase.SeedTarjetaRegalo(ctx, estado: EstadoTarjetaRegalo.Anulada).Codigo,
                _ => TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 100m, saldo: 0m,
                    estado: EstadoTarjetaRegalo.Agotada).Codigo
            };
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 100m });
            dto.CodigoTarjetaRegalo = codigo;

            await Assert.ThrowsAsync<TarjetaRegaloNoDisponibleException>(
                () => sut.CrearPedidoYPrepararPagoAsync(dto));

            using var verify = db.CreateContext();
            Assert.False(await verify.Pedidos.AnyAsync());
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
            Assert.False(await verify.MovimientosStock.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearPedido_CoberturaTotalSinStock_LanzaYRevierteTodo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 100m, stock: 1);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 200m);
            var sut = Sut.CreacionPedido(ctx);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 2, PrecioUnitario = 100m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;

            await Assert.ThrowsAsync<StockInsuficienteException>(
                () => sut.CrearPedidoYPrepararPagoAsync(dto));

            using var verify = db.CreateContext();
            Assert.False(await verify.Pedidos.AnyAsync());
            Assert.False(await verify.DetallesPedido.AnyAsync());
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(200m, tarjetaDb.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjetaDb.Estado);
            Assert.False(await verify.MovimientosTarjetaRegalo.AnyAsync());
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(1, stock);
            Assert.False(await verify.MovimientosStock.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
        }

        [Fact]
        public async Task CrearPedido_AplicarCanjeFalla_ReviertePedidoStockYTodo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx, precio: 200m, stock: 5);
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 200m);
            var tarjetas = new Mock<ITarjetaRegaloCommandService>();
            tarjetas.Setup(x => x.AplicarCanjeAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TarjetaRegaloNoDisponibleException("La tarjeta no está disponible para el canje."));
            var sut = Sut.CreacionPedido(ctx, tarjetas: tarjetas.Object);
            var dto = Dto(usuario.UsuarioId, MetodoPago.MercadoPago,
                new CrearPedidoDetalleDto { ProductoId = producto.ProductoId, Cantidad = 1, PrecioUnitario = 200m });
            dto.CodigoTarjetaRegalo = tarjeta.Codigo;

            await Assert.ThrowsAsync<TarjetaRegaloNoDisponibleException>(
                () => sut.CrearPedidoYPrepararPagoAsync(dto));

            tarjetas.Verify(x => x.AplicarCanjeAsync(
                tarjeta.TarjetaRegaloId, It.IsAny<int>(), 200m, It.IsAny<CancellationToken>()), Times.Once);

            using var verify = db.CreateContext();
            Assert.False(await verify.Pedidos.AnyAsync());
            Assert.False(await verify.DetallesPedido.AnyAsync());
            var stock = await verify.Productos.AsNoTracking()
                .Where(p => p.ProductoId == producto.ProductoId).Select(p => p.Stock).SingleAsync();
            Assert.Equal(5, stock); // la reserva se revierte con la transacción
            Assert.False(await verify.MovimientosStock.AnyAsync());
            Assert.False(await verify.EventosOutbox.AnyAsync());
            var tarjetaDb = await verify.TarjetasRegalo.AsNoTracking()
                .FirstAsync(t => t.TarjetaRegaloId == tarjeta.TarjetaRegaloId);
            Assert.Equal(200m, tarjetaDb.Saldo);
        }
    }
}
