using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using TiendaOnline.Domain.Entities;
using static Microsoft.Playwright.Assertions;

namespace TiendaOnline.E2E
{
    /// <summary>
    /// Smoke test 4: compra por transferencia bancaria y subida del comprobante con un
    /// archivo real desde el input file del browser. El tramo externo de Cloudinary es
    /// el fake (la URL vuelve al pedido); el archivo atraviesa el form multipart real,
    /// el antiforgery y el service de transferencias. El stock no se reserva hasta que
    /// el admin apruebe el pago, así que la base queda con el pedido Pendiente y el
    /// comprobante guardado.
    /// </summary>
    [Collection("E2E")]
    public class Smoke4_TransferenciaConComprobante
    {
        private readonly E2EFixture _fixture;

        public Smoke4_TransferenciaConComprobante(E2EFixture fixture)
        {
            _fixture = fixture;
        }

        [Fact]
        public async Task CompraPorTransferencia_SubeComprobanteYQuedaPendienteDeAprobacion()
        {
            var stockAntes = _fixture.ConDb(ctx => ctx.Productos
                .AsNoTracking()
                .Single(p => p.Nombre == E2EFixture.NombreProductoTienda).Stock);

            var contexto = await _fixture.CrearContextoAsync();
            var page = await contexto.NewPageAsync();

            await CapturasDeFalla.SiFallaAsync(page, "smoke4", async () =>
            {
                await _fixture.LoginAsync(page, E2EFixture.EmailClienteSeed);
                // El post-login del cliente vuelve a la tienda.
                await page.WaitForURLAsync(new Regex($"^{Regex.Escape(_fixture.BaseUrl)}/$"));

                // La card del producto del fixture, no la primera del catálogo: el
                // orden alfabético cambia con los productos que crean otros smokes.
                await page.GotoAsync($"{_fixture.BaseUrl}/Productos");
                var tarjeta = page.Locator(".card", new PageLocatorOptions { HasText = E2EFixture.NombreProductoTienda }).First;
                await tarjeta.Locator("button:has-text(\"Agregar al carrito\")").ClickAsync();
                await Expect(page.GetByText("Producto agregado al carrito.")).ToBeVisibleAsync();

                // Checkout: retiro en el local + transferencia bancaria.
                await page.GotoAsync($"{_fixture.BaseUrl}/Checkout/CheckOut");
                await Expect(page.GetByText(E2EFixture.NombreProductoTienda).First).ToBeVisibleAsync();
                await page.ClickAsync("label[for=\"radioLocal\"]");
                await Expect(page.Locator("#btnContinuarAlPago")).ToBeEnabledAsync();
                await page.ClickAsync("#btnContinuarAlPago");
                await page.CheckAsync("#metodoTransferencia");
                await Expect(page.Locator("#btnConfirmarCompra")).ToBeEnabledAsync();
                await page.ClickAsync("#btnConfirmarCompra");

                // El checkout de transferencia cierra en las instrucciones del pedido
                // (action por query: /Pedidos/Instrucciones?id=N).
                await page.WaitForURLAsync("**/Pedidos/Instrucciones?id=*");
                await Expect(page.GetByText("Transferencia bancaria")).ToBeVisibleAsync();
                await Expect(page.GetByText("Total a transferir")).ToBeVisibleAsync();

                // Subida real del comprobante: el PDF de mentira atraviesa el input
                // file del browser, el form multipart, el antiforgery y el fake de
                // Cloudinary. La extensión y el tamaño son los que valida el controller.
                await page.SetInputFilesAsync("input[type=\"file\"][name=\"archivo\"]", new FilePayload
                {
                    Name = "comprobante-e2e.pdf",
                    MimeType = "application/pdf",
                    Buffer = "%PDF-1.4 comprobante de prueba E2E"u8.ToArray()
                });
                await page.Locator("button:has-text(\"Enviar comprobante\")").ClickAsync();

                // El POST redirige al detalle del pedido con el aviso del comprobante.
                await page.WaitForURLAsync("**/Pedidos/Detalles/*");
                await Expect(page.GetByText("Comprobante recibido. Te avisamos cuando verifiquemos el pago.")).ToBeVisibleAsync();
                await Expect(page.GetByText("Ver comprobante")).ToBeVisibleAsync();
            });

            var pedidoId = int.Parse(Regex.Match(page.Url, @"/Pedidos/Detalles/(\d+)").Groups[1].Value);
            await contexto.DisposeAsync();

            // Efectos en la base: pedido por transferencia Pendiente (el stock se
            // reserva recién con la aprobación del admin) y comprobante guardado.
            var pedido = _fixture.ConDb(ctx => ctx.Pedidos
                .Include(p => p.DetallesPedido)
                .AsNoTracking()
                .Single(p => p.PedidoId == pedidoId));
            Assert.Equal(MetodoPago.Transferencia, pedido.MetodoPago);
            Assert.Equal(EstadoPedido.Nuevo, pedido.Estado);
            Assert.Equal(EstadoPago.Pendiente, pedido.EstadoPago);
            Assert.NotNull(pedido.ComprobanteUrl);
            Assert.Contains("comprobantes/Pedido-", pedido.ComprobanteUrl);
            Assert.NotNull(pedido.FechaComprobante);
            Assert.Single(pedido.DetallesPedido);

            var stockDespues = _fixture.ConDb(ctx => ctx.Productos
                .AsNoTracking()
                .Single(p => p.Nombre == E2EFixture.NombreProductoTienda).Stock);
            Assert.Equal(stockAntes, stockDespues);
        }
    }
}
