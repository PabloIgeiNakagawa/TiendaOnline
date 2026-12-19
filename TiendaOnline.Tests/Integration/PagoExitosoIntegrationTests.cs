using System.Net;
using Moq;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Common;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Retorno de MercadoPago (PagoExitoso): el query string es input del navegador.
    /// El external_reference declarado tiene que coincidir con el pedido del pago
    /// traído de MP antes de confirmar — si no coincide, no se confirma nada.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class PagoExitosoIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public PagoExitosoIntegrationTests(TestApp app)
        {
            _app = app;
        }

        [Fact]
        public async Task PagoExitoso_ExternalReferenceNoCoincideConElPago_NoConfirmaNiVaciaCarrito()
        {
            _app.ResetMocks();
            var (usuario, pedido) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "pago-exitoso-mismatch@test.local");
                var producto = TestDatabase.SeedProducto(ctx);
                var p = TestDatabase.SeedPedido(ctx, u, producto, cantidad: 1);
                return (u, p);
            });
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("555", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new InfoPagoDto
                {
                    PedidoId = pedido.PedidoId + 1, // el pago pertenece a otro pedido
                    Estado = "approved",
                    MontoPagado = 100m,
                    TransaccionId = "MP-555"
                });

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/Pedidos/PagoExitoso?external_reference={pedido.PedidoId}&payment_id=555");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            // El mismatch no puede terminar en la vista de éxito.
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("¡Gracias por tu compra!", html);
            Assert.Contains("Estamos verificando tu pago", html);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);
        }

        [Fact]
        public async Task PagoExitoso_ExternalReferenceNoNumerica_NoConfirma()
        {
            _app.ResetMocks();
            var (usuario, pedido) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "pago-exitoso-nonum@test.local");
                var producto = TestDatabase.SeedProducto(ctx);
                var p = TestDatabase.SeedPedido(ctx, u, producto, cantidad: 1);
                return (u, p);
            });
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("556", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new InfoPagoDto
                {
                    PedidoId = pedido.PedidoId,
                    Estado = "approved",
                    MontoPagado = 100m,
                    TransaccionId = "MP-556"
                });

            // El policy de ownership resuelve el pedido por el query `id`; la action
            // recibe un external_reference no numérico que debe frenar la confirmación.
            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/Pedidos/PagoExitoso?id={pedido.PedidoId}&external_reference=no-es-numero&payment_id=556");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("¡Gracias por tu compra!", html);
            Assert.Contains("Estamos verificando tu pago", html);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task PagoExitoso_ExternalReferenceCoincide_ConfirmaYVaciaCarrito()
        {
            _app.ResetMocks();
            var (usuario, pedido) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "pago-exitoso-ok@test.local");
                var producto = TestDatabase.SeedProducto(ctx);
                var p = TestDatabase.SeedPedido(ctx, u, producto, cantidad: 1);
                return (u, p);
            });
            var infoPago = new InfoPagoDto
            {
                PedidoId = pedido.PedidoId,
                Estado = "approved",
                MontoPagado = 100m,
                TransaccionId = "MP-557"
            };
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("557", It.IsAny<CancellationToken>()))
                .ReturnsAsync(infoPago);
            _app.ConfirmacionPago
                .Setup(x => x.ConfirmarPagoAsync(infoPago, It.IsAny<CancellationToken>()))
                .ReturnsAsync(ResultadoPago.Exito());

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/Pedidos/PagoExitoso?external_reference={pedido.PedidoId}&payment_id=557");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("¡Gracias por tu compra!", html);
            Assert.Contains("Aprobado", html);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(infoPago, It.IsAny<CancellationToken>()),
                Times.Once);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Once);
        }

        [Fact]
        public async Task PagoExitoso_PagoTodaviaNoAprobado_MuestraRevisionSinExito()
        {
            _app.ResetMocks();
            var (usuario, pedido) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "pago-exitoso-pendiente@test.local");
                var producto = TestDatabase.SeedProducto(ctx);
                var p = TestDatabase.SeedPedido(ctx, u, producto, cantidad: 1);
                return (u, p);
            });
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("558", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new InfoPagoDto
                {
                    PedidoId = pedido.PedidoId,
                    Estado = "pending",
                    MontoPagado = 100m,
                    TransaccionId = "MP-558"
                });

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/Pedidos/PagoExitoso?external_reference={pedido.PedidoId}&payment_id=558");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("¡Gracias por tu compra!", html);
            Assert.Contains("Estamos verificando tu pago", html);
            _app.ConfirmacionPago.Verify(
                x => x.ConfirmarPagoAsync(It.IsAny<InfoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task PagoExitoso_ConfirmacionRechazada_MuestraRevisionConElMotivo()
        {
            _app.ResetMocks();
            var (usuario, pedido) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "pago-exitoso-monto@test.local");
                var producto = TestDatabase.SeedProducto(ctx);
                var p = TestDatabase.SeedPedido(ctx, u, producto, cantidad: 1);
                return (u, p);
            });
            var infoPago = new InfoPagoDto
            {
                PedidoId = pedido.PedidoId,
                Estado = "approved",
                MontoPagado = 99m,
                TransaccionId = "MP-559"
            };
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("559", It.IsAny<CancellationToken>()))
                .ReturnsAsync(infoPago);
            _app.ConfirmacionPago
                .Setup(x => x.ConfirmarPagoAsync(infoPago, It.IsAny<CancellationToken>()))
                .ReturnsAsync(ResultadoPago.Fallo(MotivoPago.MontoNoCoincide));

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/Pedidos/PagoExitoso?external_reference={pedido.PedidoId}&payment_id=559");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("¡Gracias por tu compra!", html);
            Assert.Contains("Estamos verificando tu pago", html);
            Assert.Contains("monto distinto", html); // el motivo viaja en el toast, no como éxito
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);
        }
    }
}
