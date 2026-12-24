using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// El webhook de MercadoPago, testeado de punta a punta contra la app real:
    /// ruteo, validator de firma y delegación en ConfirmarPagoAsync.
    /// Los servicios externos van mockeados; la lógica interna de confirmación
    /// ya está cubierta por la suite de servicios (26 tests del flujo de dinero).
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class WebhookIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public WebhookIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static StringContent Json(string contenido) => new(contenido, Encoding.UTF8, "application/json");

        [Fact]
        public async Task MercadoPagoWebhook_FirmaInvalida_Retorna401()
        {
            // Arrange: la firma no valida (default del mock) → rechazo sin procesar nada.
            _app.ResetMocks();
            _app.Payment.Setup(x => x.ValidarFirma(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(false);
            var client = _app.CreateAnonymousClient();

            // Act
            var response = await client.PostAsync("/api/pagos/mercadopago?topic=payment&id=99", Json("{}"));

            // Assert
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task MercadoPagoWebhook_FirmaValida_ConfirmaElPago()
        {
            // Arrange
            _app.ResetMocks();
            var infoPago = new InfoPagoDto { PedidoId = 1, Estado = "approved", MontoPagado = 100m, TransaccionId = "MP-1" };
            _app.Payment.Setup(x => x.ValidarFirma(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(true);
            _app.Payment.Setup(x => x.ObtenerDetallesPagoAsync("99", It.IsAny<CancellationToken>()))
                .ReturnsAsync(infoPago);
            _app.ConfirmacionPago.Setup(x => x.ConfirmarPagoAsync(infoPago, It.IsAny<CancellationToken>()))
                .ReturnsAsync(ResultadoPago.Exito());
            var client = _app.CreateAnonymousClient();

            // Act
            var response = await client.PostAsync("/api/pagos/mercadopago?topic=payment&id=99", Json("{}"));

            // Assert: webhook efectivo (200) y la confirmación delegada usando el pago traído de MP.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(infoPago, It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task MercadoPagoWebhook_SinId_Retorna200SinConsultarMercadoPago()
        {
            // Arrange: firma válida pero sin id en query ni en body → OK temprano de cortesía.
            _app.ResetMocks();
            _app.Payment.Setup(x => x.ValidarFirma(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(true);
            var client = _app.CreateAnonymousClient();

            // Act
            var response = await client.PostAsync("/api/pagos/mercadopago?topic=payment", Json("{}"));

            // Assert: cortesía de MP (el webhook siempre responde 200 si algo llegó sin vínculo),
            // y sin tocar nada: con el Reset del Arrange, "never" ahora es un conteo confiable.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            _app.Payment.Verify(x => x.ObtenerDetallesPagoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        // ------------------------------------------------------------------
        // Compra de gift cards por Mercado Pago (external_reference GIFTCARD-{id})
        // ------------------------------------------------------------------

        [Fact]
        public async Task MercadoPagoWebhook_GiftCardAprobado_ConfirmaCompraYEmiteTarjetasSinPasarPorPedidos()
        {
            // Arrange: compra online pendiente + pago aprobado de MP con la referencia GIFTCARD-.
            _app.ResetMocks();
            var compra = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx, "webhook-giftcard-ok@test.local");
                return TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 15000m, cantidad: 2,
                    metodoPago: MetodoPago.MercadoPago);
            });
            var infoPago = new InfoPagoDto
            {
                Estado = "approved",
                MontoPagado = 30000m,
                TransaccionId = "MP-GC-88",
                ExternalReference = $"GIFTCARD-{compra.CompraTarjetaRegaloId}"
            };
            _app.Payment.Setup(x => x.ValidarFirma(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(true);
            _app.Payment.Setup(x => x.ObtenerDetallesPagoAsync("88", It.IsAny<CancellationToken>()))
                .ReturnsAsync(infoPago);
            var client = _app.CreateAnonymousClient();

            // Act
            var response = await client.PostAsync("/api/pagos/mercadopago?topic=payment&id=88", Json("{}"));

            // Assert: el webhook de gift card no toca el flujo de pedidos; emite las
            // tarjetas con el service real y encola el evento contable.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);

            var estado = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Where(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .Select(c => c.Estado)
                .Single());
            Assert.Equal(EstadoCompraTarjetaRegalo.Pagada, estado);

            var tarjetas = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Count(t => t.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId));
            Assert.Equal(2, tarjetas);

            var hayEvento = _app.WithDb(ctx => ctx.EventosOutbox.AsNoTracking()
                .Any(e => e.Tipo == EventosTesoreria.TarjetaRegaloEmitida
                    && e.Payload.Contains($"\"compraTarjetaRegaloId\":{compra.CompraTarjetaRegaloId}")));
            Assert.True(hayEvento);
        }

        [Fact]
        public async Task MercadoPagoWebhook_GiftCardRechazado_NoEmiteNiCambiaElEstado()
        {
            // Arrange: MP manda el pago en estado no aprobado. La compra sigue
            // Pendiente (el cliente puede reintentar) hasta vencer a las 24 h.
            _app.ResetMocks();
            var compra = _app.WithDb(ctx =>
            {
                var usuario = TestDatabase.SeedUsuario(ctx, "webhook-giftcard-rechazo@test.local");
                return TestDatabase.SeedCompraTarjetaRegalo(ctx, usuario, montoUnitario: 25000m, cantidad: 1,
                    metodoPago: MetodoPago.MercadoPago);
            });
            _app.Payment.Setup(x => x.ValidarFirma(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(true);
            _app.Payment.Setup(x => x.ObtenerDetallesPagoAsync("89", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new InfoPagoDto
                {
                    Estado = "rejected",
                    MontoPagado = 25000m,
                    TransaccionId = "MP-GC-89",
                    ExternalReference = $"GIFTCARD-{compra.CompraTarjetaRegaloId}"
                });
            var client = _app.CreateAnonymousClient();

            // Act
            var response = await client.PostAsync("/api/pagos/mercadopago?topic=payment&id=89", Json("{}"));

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var estado = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Where(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .Select(c => c.Estado)
                .Single());
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente, estado);
            var tarjetas = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Count(t => t.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId));
            Assert.Equal(0, tarjetas);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }
}
