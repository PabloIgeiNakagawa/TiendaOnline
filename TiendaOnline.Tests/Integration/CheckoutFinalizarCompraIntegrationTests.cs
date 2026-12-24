using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.Common;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// El POST real de FinalizarCompra contra la app: antiforgery (token leído del
    /// form de /Checkout + cookie del client), binding del ViewModel del wizard
    /// (entrega + pago en un solo POST), recotización del envío contra ZonasEnvio
    /// (el POST jamás define dinero), dirección guardada leída de la BD con
    /// ownership server-side y destinos de redirect. La creación del pedido queda
    /// moqueada: su lógica tiene cobertura unitaria; acá se prueba el cauce completo
    /// del checkout.
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class CheckoutFinalizarCompraIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public CheckoutFinalizarCompraIntegrationTests(TestApp app)
        {
            _app = app;
        }

        private static string ExtraerTokenAntiforgery(string html)
        {
            var coincidencia = Regex.Match(
                html,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");

            Assert.True(coincidencia.Success, "El formulario no renderizó el token de antiforgery.");
            return coincidencia.Groups[1].Value;
        }

        // GET de la página del checkout: entrega la cookie de antiforgery (queda en el
        // cookie jar del client) y el token embebido en el form. Ambos viajan juntos
        // al POST siguiente, como en el browser.
        private async Task<string> IrAlCheckoutYTomarTokenAsync(HttpClient client)
        {
            var response = await client.GetAsync("/Checkout/CheckOut");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            return ExtraerTokenAntiforgery(await response.Content.ReadAsStringAsync());
        }

        private void SetupCarritoValido(int productoId = 5, decimal precio = 100m, int cantidad = 2)
        {
            var items = new List<ItemCarrito>
            {
                new ItemCarrito
                {
                    ProductoId = productoId,
                    Nombre = "Producto Test",
                    Precio = precio,
                    PrecioLista = precio,
                    Cantidad = cantidad,
                    ImagenUrl = "producto.png"
                }
            };

            // El carrito validado viaja en el resultado: el checkout no relee el storage.
            _app.Carrito.Setup(x => x.ValidarStockAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<ValidacionStockDto>.Success(new ValidacionStockDto
                {
                    TodoOK = true,
                    Items = items
                }));
        }

        private CrearPedidoDto? _dtoCapturado;

        private void SetupCrearPedido(int pedidoIdDevuelto)
            => SetupCrearPedido(new PedidoPagoDto { PedidoId = pedidoIdDevuelto });

        private void SetupCrearPedido(PedidoPagoDto respuesta)
        {
            _app.CreacionPedido
                .Setup(x => x.CrearPedidoYPrepararPagoAsync(It.IsAny<CrearPedidoDto>(), It.IsAny<CancellationToken>()))
                .Callback<CrearPedidoDto, CancellationToken>((dto, _) => _dtoCapturado = dto)
                .ReturnsAsync(respuesta);
        }

        private static Dictionary<string, string> FormBase(string token, string metodoEntrega, string metodoPagoId)
            => new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["MetodoEntrega"] = metodoEntrega,
                ["MetodoPagoId"] = metodoPagoId
            };

        private static Direccion SembrarDireccion(TiendaContext ctx, int usuarioId, string etiqueta = "Casa",
            string calle = "San Martin", string numero = "123", string localidad = "Cordoba",
            string provincia = "Córdoba", string codigoPostal = "5000")
        {
            var direccion = new Direccion
            {
                UsuarioId = usuarioId,
                Etiqueta = etiqueta,
                Calle = calle,
                Numero = numero,
                Localidad = localidad,
                Provincia = provincia,
                CodigoPostal = codigoPostal,
                Activo = true
            };
            ctx.Direcciones.Add(direccion);
            ctx.SaveChanges();
            return direccion;
        }

        [Fact]
        public async Task FinalizarCompra_RetiroLocalTransferencia_CreaPedidoYVaciaElCarrito()
        {
            // Arrange: usuario real en la DB, pedido moqueado, carrito válido.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-retiro@test.local"));
            SetupCarritoValido(productoId: 5, precio: 100m, cantidad: 2);
            SetupCrearPedido(pedidoIdDevuelto: 97);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            // SubTotal y CostoEnvio "envenenados": display del wizard que el binding
            // acepta pero el server nunca usa (el dinero se recalcula de siempre).
            var form = FormBase(token, "0", "2"); // RetiroLocal, Transferencia
            form["SubTotal"] = "123.45";
            form["CostoEnvio"] = "999";

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: pedido creado con los datos del server (no los envenenados).
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Instrucciones", response.Headers.Location?.ToString() ?? string.Empty);

            Assert.NotNull(_dtoCapturado);
            Assert.Equal(usuario.UsuarioId, _dtoCapturado.UsuarioId);
            Assert.Equal(MetodoPago.Transferencia, _dtoCapturado.MetodoPago);
            Assert.False(_dtoCapturado.EsEnvioADomicilio);
            Assert.Equal(0m, _dtoCapturado.CostoEnvio); // retiro = $0, no el 999 del form

            var item = Assert.Single(_dtoCapturado.Items);
            Assert.Equal(5, item.ProductoId);
            Assert.Equal(2, item.Cantidad);
            Assert.Equal(100m, item.PrecioUnitario); // del carrito refrescado, no del POST

            // Transferencia: el carrito se vacía recién cuando el pedido quedó armado,
            // y por Mercado Pago no pasa nada (esa ruta es del test de preferencia).
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Once);
            _app.Payment.Verify(
                x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);

            // La confirmación sale con la creación: la transferencia no tiene un paso
            // externo posterior que pueda compensar el pedido.
            _app.CreacionPedido.Verify(
                x => x.EncolarConfirmacionPedido(It.IsAny<PedidoPagoDto>()),
                Times.Once);
        }

        [Fact]
        public async Task FinalizarCompra_EnvioDomicilio_NuevaDireccion_RecotizaElCostoDesdeZonas()
        {
            // Arrange: las 24 zonas ya están sembradas por el boot idempotente de Program
            // (DbInitializer.SeedZonasEnvio), así que tiramos del precio real de "Misiones"
            // y probamos el match case-insensitive de la provincia del form ("misiones").
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-envio@test.local"));
            var costoMisiones = _app.WithDb(ctx =>
                ctx.ZonasEnvio.AsNoTracking().Single(z => z.Provincia == "Misiones").Costo);
            SetupCarritoValido(productoId: 7, precio: 250m, cantidad: 1);
            SetupCrearPedido(pedidoIdDevuelto: 98);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "1", "2"); // EnvioDomicilio, Transferencia
            form["CostoEnvio"] = "999"; // envenenado: se re-cotiza contra la zona, siempre
            form["NuevaDireccion.Etiqueta"] = "Cabaña";
            form["NuevaDireccion.Provincia"] = "misiones";
            form["NuevaDireccion.Localidad"] = "Posadas";
            form["NuevaDireccion.CodigoPostal"] = "3300";
            form["NuevaDireccion.Calle"] = "Av. Siempre Viva";
            form["NuevaDireccion.Numero"] = "742";

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: el costo viene de la tabla, no del POST ni del carrito.
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Instrucciones", response.Headers.Location?.ToString() ?? string.Empty);

            Assert.NotNull(_dtoCapturado);
            Assert.True(_dtoCapturado.EsEnvioADomicilio);
            Assert.Equal(costoMisiones, _dtoCapturado.CostoEnvio);
            Assert.Equal("misiones", _dtoCapturado.EnvioProvincia);
            Assert.Equal("Av. Siempre Viva", _dtoCapturado.EnvioCalle);
            Assert.Equal("742", _dtoCapturado.EnvioNumero);

            // La dirección nueva queda guardada en el perfil del usuario (service real).
            var guardadaEnPerfil = _app.WithDb(ctx => ctx.Direcciones.AsNoTracking()
                .Any(d => d.UsuarioId == usuario.UsuarioId && d.Etiqueta == "Cabaña"));
            Assert.True(guardadaEnPerfil);
        }

        [Fact]
        public async Task FinalizarCompra_EnvioDomicilio_DireccionGuardada_TomaLosDatosDeLaBase()
        {
            // Arrange: la dirección guardada viaja SOLO como id — ni provincia ni calle
            // ni dinero. El server la lee del usuario (ownership) y la provincia de la
            // BD es la que dispara la re-cotización.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-guardada@test.local"));
            var direccionId = _app.WithDb(ctx => SembrarDireccion(ctx, usuario.UsuarioId,
                calle: "Bv. Los Andes", numero: "987", provincia: "Córdoba").DireccionId);
            var costoCordoba = _app.WithDb(ctx =>
                ctx.ZonasEnvio.AsNoTracking().Single(z => z.Provincia == "Córdoba").Costo);
            SetupCarritoValido();
            SetupCrearPedido(pedidoIdDevuelto: 101);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            // Act: el POST no manda ningún dato de la dirección (tampoco envenenados):
            // solo el id y el método de pago.
            var form = FormBase(token, "1", "2"); // EnvioDomicilio, Transferencia
            form["DireccionSeleccionadaId"] = direccionId.ToString();
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: todos los datos de envío vienen de la BD.
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Instrucciones", response.Headers.Location?.ToString() ?? string.Empty);

            Assert.NotNull(_dtoCapturado);
            Assert.True(_dtoCapturado.EsEnvioADomicilio);
            Assert.Equal(costoCordoba, _dtoCapturado.CostoEnvio);
            Assert.Equal("Córdoba", _dtoCapturado.EnvioProvincia);
            Assert.Equal("Bv. Los Andes", _dtoCapturado.EnvioCalle);
            Assert.Equal("987", _dtoCapturado.EnvioNumero);
            Assert.Equal("5000", _dtoCapturado.EnvioCodigoPostal);

            // La guardada ya vive en el perfil: no se vuelve a guardar (solo queda
            // la sembrada — el service de direcciones corre real contra la DB).
            var totalDirecciones = _app.WithDb(ctx => ctx.Direcciones.AsNoTracking()
                .Count(d => d.UsuarioId == usuario.UsuarioId));
            Assert.Equal(1, totalDirecciones);
        }

        [Fact]
        public async Task FinalizarCompra_EnvioDomicilio_SubtotalAlcanzaUmbral_CostoEnvioCero()
        {
            // El subtotal de productos (precios efectivos del carrito validado) alcanza
            // el umbral configurado: el envío a domicilio se recotiza a $0 aunque el POST
            // intente envenenar el costo y aunque la zona tenga tarifa.
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>()))
                .Returns("50000");
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-envio-gratis@test.local"));
            var direccionId = _app.WithDb(ctx => SembrarDireccion(ctx, usuario.UsuarioId, provincia: "Córdoba").DireccionId);
            SetupCarritoValido(productoId: 7, precio: 25000m, cantidad: 2); // subtotal 50000
            SetupCrearPedido(pedidoIdDevuelto: 102);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var paginaCheckout = await client.GetAsync("/Checkout/CheckOut");
            Assert.Equal(HttpStatusCode.OK, paginaCheckout.StatusCode);
            var htmlCheckout = await paginaCheckout.Content.ReadAsStringAsync();
            Assert.Contains("data-envio-gratis-desde=\"50000\"", htmlCheckout);
            var token = ExtraerTokenAntiforgery(htmlCheckout);

            var form = FormBase(token, "1", "2"); // EnvioDomicilio, Transferencia
            form["DireccionSeleccionadaId"] = direccionId.ToString();
            form["CostoEnvio"] = "999"; // envenenado: el server recotiza contra la zona y el umbral

            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Instrucciones", response.Headers.Location?.ToString() ?? string.Empty);
            Assert.NotNull(_dtoCapturado);
            Assert.True(_dtoCapturado.EsEnvioADomicilio);
            Assert.Equal(0m, _dtoCapturado.CostoEnvio);
            Assert.Equal("Córdoba", _dtoCapturado.EnvioProvincia);
        }

        [Fact]
        public async Task FinalizarCompra_EnvioDomicilio_SubtotalMenorAlUmbral_CobraLaZona()
        {
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>()))
                .Returns("50000");
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-envio-sin-gratis@test.local"));
            var costoMisiones = _app.WithDb(ctx =>
                ctx.ZonasEnvio.AsNoTracking().Single(z => z.Provincia == "Misiones").Costo);
            SetupCarritoValido(productoId: 7, precio: 100m, cantidad: 2); // subtotal 200 < umbral
            SetupCrearPedido(pedidoIdDevuelto: 103);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "1", "2");
            form["NuevaDireccion.Etiqueta"] = "Casa";
            form["NuevaDireccion.Provincia"] = "Misiones";
            form["NuevaDireccion.Localidad"] = "Posadas";
            form["NuevaDireccion.CodigoPostal"] = "3300";
            form["NuevaDireccion.Calle"] = "Av. Siempre Viva";
            form["NuevaDireccion.Numero"] = "742";

            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.NotNull(_dtoCapturado);
            Assert.True(_dtoCapturado.EsEnvioADomicilio);
            Assert.Equal(costoMisiones, _dtoCapturado.CostoEnvio);
        }

        [Fact]
        public async Task CotizarEnvio_ConUmbral_DevuelveGratisSegunSubtotalYJsonCompleto()
        {
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>()))
                .Returns("50000");
            var costoCordoba = _app.WithDb(ctx =>
                ctx.ZonasEnvio.AsNoTracking().Single(z => z.Provincia == "Córdoba").Costo);
            var client = _app.CreateAnonymousClient();

            var conGratis = await client.GetAsync("/Checkout/CotizarEnvio?provincia=C%C3%B3rdoba&subtotal=50000");
            Assert.Equal(HttpStatusCode.OK, conGratis.StatusCode);
            using (var doc = JsonDocument.Parse(await conGratis.Content.ReadAsStringAsync()))
            {
                var raiz = doc.RootElement;
                Assert.Equal(0m, raiz.GetProperty("costo").GetDecimal());
                Assert.True(raiz.GetProperty("permitida").GetBoolean());
                Assert.True(raiz.GetProperty("envioGratis").GetBoolean());
                Assert.Equal(50000m, raiz.GetProperty("envioGratisDesde").GetDecimal());
            }

            var sinGratis = await client.GetAsync("/Checkout/CotizarEnvio?provincia=C%C3%B3rdoba&subtotal=100");
            Assert.Equal(HttpStatusCode.OK, sinGratis.StatusCode);
            using (var doc = JsonDocument.Parse(await sinGratis.Content.ReadAsStringAsync()))
            {
                var raiz = doc.RootElement;
                Assert.Equal(costoCordoba, raiz.GetProperty("costo").GetDecimal());
                Assert.True(raiz.GetProperty("permitida").GetBoolean());
                Assert.False(raiz.GetProperty("envioGratis").GetBoolean());
                Assert.Equal(50000m, raiz.GetProperty("envioGratisDesde").GetDecimal());
            }
        }

        [Fact]
        public async Task CotizarEnvio_SubtotalDecimal_SeLeeConFormatoInvariant()
        {
            // Con la cultura global es-AR el binder de decimal leería "60000.4" como
            // 600004 y marcaría envío gratis de más: el subtotal viaja como string
            // invariant y se parsea así.
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>()))
                .Returns("60000.5");
            var client = _app.CreateAnonymousClient();

            var debajo = await client.GetAsync("/Checkout/CotizarEnvio?provincia=C%C3%B3rdoba&subtotal=60000.4");
            using (var doc = JsonDocument.Parse(await debajo.Content.ReadAsStringAsync()))
            {
                Assert.False(doc.RootElement.GetProperty("envioGratis").GetBoolean());
                Assert.Equal(60000.5m, doc.RootElement.GetProperty("envioGratisDesde").GetDecimal());
            }

            var justo = await client.GetAsync("/Checkout/CotizarEnvio?provincia=C%C3%B3rdoba&subtotal=60000.5");
            using (var doc = JsonDocument.Parse(await justo.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("envioGratis").GetBoolean());
                Assert.Equal(0m, doc.RootElement.GetProperty("costo").GetDecimal());
            }
        }

        [Fact]
        public async Task FinalizarCompra_DireccionGuardadaAjena_FrenaSinCrearPedido()
        {
            // Arrange: la dirección que viaja en el POST es de OTRO usuario. El id del
            // POST no es autorización: la lectura solo alcanza las del usuario logueado.
            _app.ResetMocks();
            var duenio = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-ajena-duenio@test.local"));
            var atacante = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-ajena-ataca@test.local"));
            var direccionAjenaId = _app.WithDb(ctx => SembrarDireccion(ctx, duenio.UsuarioId).DireccionId);
            SetupCarritoValido();
            SetupCrearPedido(pedidoIdDevuelto: 102);

            var client = _app.CreateClientAs(atacante.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "1", "2");
            form["DireccionSeleccionadaId"] = direccionAjenaId.ToString();

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: de vuelta al checkout con el aviso amable; jamás se crea el pedido.
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Checkout/CheckOut", response.Headers.Location?.ToString() ?? string.Empty);
            _app.CreacionPedido.Verify(
                x => x.CrearPedidoYPrepararPagoAsync(It.IsAny<CrearPedidoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task FinalizarCompra_EnMercadoPago_RedirigeALaPreferencia()
        {
            // Arrange
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-mp@test.local"));
            SetupCarritoValido();
            SetupCrearPedido(pedidoIdDevuelto: 99);

            const string urlPreferencia = "https://sandbox.mercadopago.com.ar/preferencia-test";
            _app.Payment
                .Setup(x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(urlPreferencia);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            // Act: Mercado Pago = sale de la tienda hacia el hosted gateway.
            var form = FormBase(token, "0", "1"); // RetiroLocal, MercadoPago
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: redirect absoluto a la preferencia; el carrito NO se vacía acá
            // (eso ocurre al confirmar el pago, vía webhook/pago exitoso).
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal(urlPreferencia, response.Headers.Location?.ToString());

            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);

            // Recién con la preferencia generada el pedido queda en pie y el cliente
            // recibe la confirmación.
            _app.CreacionPedido.Verify(
                x => x.EncolarConfirmacionPedido(It.IsAny<PedidoPagoDto>()),
                Times.Once);
        }

        [Fact]
        public async Task FinalizarCompra_MercadoPagoFallaPreferencia_CancelaPedidoYConservaCarrito()
        {
            // Arrange: la preferencia de MP explota después de crear el pedido. Sin
            // compensación, el pedido quedaría activo descontando stock sin link de pago.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-mp-falla@test.local"));
            SetupCarritoValido();
            SetupCrearPedido(pedidoIdDevuelto: 103);
            _app.EstadosPedido
                .Setup(x => x.PedidoCanceladoAsync(103, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _app.Payment
                .Setup(x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("MP no disponible"));

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "0", "1"); // RetiroLocal, MercadoPago
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: vuelve al carrito con error, el pedido se canceló y el carrito
            // sigue intacto para reintentar.
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Carrito", response.Headers.Location?.ToString() ?? string.Empty);
            _app.EstadosPedido.Verify(
                x => x.PedidoCanceladoAsync(103, It.IsAny<CancellationToken>()),
                Times.Once);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);

            // Pedido compensado: el cliente no recibe la confirmación de un pedido
            // que se canceló.
            _app.CreacionPedido.Verify(
                x => x.EncolarConfirmacionPedido(It.IsAny<PedidoPagoDto>()),
                Times.Never);
        }

        [Fact]
        public async Task FinalizarCompra_SinTokenAntiforgery_NoCreaPedido()
        {
            // Arrange: POST directo con form válido pero sin __RequestVerificationToken
            // (tampoco cookie de antiforgery: el client nunca visitó el checkout).
            _app.ResetMocks();
            SetupCarritoValido();
            SetupCrearPedido(pedidoIdDevuelto: 100);

            var client = _app.CreateClientAs(4242);

            var form = FormBase("", "0", "2"); // Sin token
            form["__RequestVerificationToken"] = ""; // explícito vacío

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: el filtro de antiforgery corta antes de tocar nada (400) y el
            // pedido jamás se crea ni el carrito se toca.
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            _app.CreacionPedido.Verify(
                x => x.CrearPedidoYPrepararPagoAsync(It.IsAny<CrearPedidoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);
        }

        // ------------------------------------------------------------------
        // Gift card: validación en vivo y checkout
        // ------------------------------------------------------------------

        [Fact]
        public async Task ValidarTarjetaRegalo_Valida_DevuelveSaldoYMontoAplicableAcotadoAlTotal()
        {
            // Arrange: tarjeta activa de 30.000 sembrada para el usuario logueado.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "checkout-validar-gift@test.local");
                TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 30000m, codigo: "TS-AAAA-BBBB-CCCC");
                return u;
            });
            var client = _app.CreateClientAs(usuario.UsuarioId);

            // Act: código en minúsculas (se normaliza) y total menor al saldo.
            var response = await client.GetAsync("/Checkout/ValidarTarjetaRegalo?codigo=ts-aaaa-bbbb-cccc&total=12000");

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var raiz = json.RootElement;
            Assert.True(raiz.GetProperty("valida").GetBoolean());
            Assert.Equal(30000m, raiz.GetProperty("saldo").GetDecimal());
            Assert.Equal(12000m, raiz.GetProperty("montoAplicable").GetDecimal());

            // El aplicable nunca supera el saldo de la tarjeta.
            var conTotalMayor = await client.GetAsync("/Checkout/ValidarTarjetaRegalo?codigo=TS-AAAA-BBBB-CCCC&total=50000");
            using var jsonMayor = JsonDocument.Parse(await conTotalMayor.Content.ReadAsStringAsync());
            Assert.Equal(30000m, jsonMayor.RootElement.GetProperty("montoAplicable").GetDecimal());
        }

        [Fact]
        public async Task ValidarTarjetaRegalo_CodigoInexistenteOInvalido_ValidaFalse()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "checkout-validar-gift-mala@test.local").UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var inexistente = await client.GetAsync("/Checkout/ValidarTarjetaRegalo?codigo=TS-ZZZZ-ZZZZ-ZZZZ&total=1000");
            Assert.Equal(HttpStatusCode.OK, inexistente.StatusCode);
            using var jsonInexistente = JsonDocument.Parse(await inexistente.Content.ReadAsStringAsync());
            Assert.False(jsonInexistente.RootElement.GetProperty("valida").GetBoolean());
            Assert.Equal(0m, jsonInexistente.RootElement.GetProperty("saldo").GetDecimal());
            Assert.Equal(0m, jsonInexistente.RootElement.GetProperty("montoAplicable").GetDecimal());

            var formatoMalo = await client.GetAsync("/Checkout/ValidarTarjetaRegalo?codigo=basura&total=1000");
            using var jsonMalo = JsonDocument.Parse(await formatoMalo.Content.ReadAsStringAsync());
            Assert.False(jsonMalo.RootElement.GetProperty("valida").GetBoolean());
        }

        [Fact]
        public async Task ValidarTarjetaRegalo_Anonimo_Retorna401()
        {
            _app.ResetMocks();
            var response = await _app.CreateAnonymousClient()
                .GetAsync("/Checkout/ValidarTarjetaRegalo?codigo=TS-AAAA-BBBB-CCCC&total=1000");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task FinalizarCompra_ConCodigoGiftCard_ElCodigoViajaEnElDtoYNoEnElTotal()
        {
            // Arrange: compra por transferencia con un código de gift card cargado
            // (la creación del pedido está moqueada: acá se prueba el binding y el cauce).
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-gift-parcial@test.local"));
            SetupCarritoValido(productoId: 5, precio: 100m, cantidad: 2);
            SetupCrearPedido(new PedidoPagoDto
            {
                PedidoId = 120,
                Items = new List<ItemPagoDto> { new() { Nombre = "Producto Test", Cantidad = 2, PrecioUnitario = 100m } },
                CostoEnvio = 0,
                MontoConTarjetaRegalo = 0
            });

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "0", "2"); // RetiroLocal, Transferencia
            form["CodigoTarjetaRegalo"] = "TS-TEST-CODE-1234";

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Instrucciones", response.Headers.Location?.ToString() ?? string.Empty);
            Assert.NotNull(_dtoCapturado);
            Assert.Equal("TS-TEST-CODE-1234", _dtoCapturado.CodigoTarjetaRegalo);
            Assert.False(_dtoCapturado.EsEnvioADomicilio);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Once);
            _app.CreacionPedido.Verify(x => x.EncolarConfirmacionPedido(It.IsAny<PedidoPagoDto>()), Times.Once);
            _app.Payment.Verify(
                x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task FinalizarCompra_CoberturaTotalGiftCard_RedirigeADetallesSinPasarelaNYEncolaConfirmacion()
        {
            // Arrange: el pedido que devuelve la creación cubre el total con gift
            // card (ítems + envío = 200 y MontoConTarjetaRegalo = 200): el pedido
            // nació pagado y no debe pasar por la pasarela ni vaciar antes el carrito.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-gift-total@test.local"));
            SetupCarritoValido(productoId: 5, precio: 100m, cantidad: 2);
            var respuesta = new PedidoPagoDto
            {
                PedidoId = 121,
                Items = new List<ItemPagoDto> { new() { Nombre = "Producto Test", Cantidad = 2, PrecioUnitario = 100m } },
                CostoEnvio = 0,
                MontoConTarjetaRegalo = 200m
            };
            SetupCrearPedido(respuesta);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "0", "1"); // RetiroLocal, MercadoPago
            form["CodigoTarjetaRegalo"] = "TS-TEST-TOTAL-200";

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert: redirect al detalle del pedido, sin pasarela, con confirmación
            // encolada y carrito vaciado.
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.StartsWith("/Pedidos/Detalles/121", response.Headers.Location?.ToString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(_dtoCapturado);
            Assert.Equal("TS-TEST-TOTAL-200", _dtoCapturado.CodigoTarjetaRegalo);
            _app.Payment.Verify(
                x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Never);
            _app.CreacionPedido.Verify(
                x => x.EncolarConfirmacionPedido(It.Is<PedidoPagoDto>(p => p.PedidoId == 121)),
                Times.Once);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Once);
        }

        [Fact]
        public async Task FinalizarCompra_GiftCardParcial_GeneraPreferenciaDeMercadoPago()
        {
            // Arrange: la gift card cubre solo una parte (50 de 250): el pedido no
            // está pago; sigue el cauce normal de Mercado Pago por el neto.
            _app.ResetMocks();
            var usuario = _app.WithDb(ctx => TestDatabase.SeedUsuario(ctx, "checkout-gift-mp-parcial@test.local"));
            SetupCarritoValido(productoId: 5, precio: 100m, cantidad: 2);
            SetupCrearPedido(new PedidoPagoDto
            {
                PedidoId = 122,
                Items = new List<ItemPagoDto> { new() { Nombre = "Producto Test", Cantidad = 2, PrecioUnitario = 100m } },
                CostoEnvio = 0,
                MontoConTarjetaRegalo = 50m
            });
            const string urlPreferencia = "https://sandbox.mercadopago.com.ar/preferencia-gift-parcial";
            _app.Payment
                .Setup(x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(urlPreferencia);

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = await IrAlCheckoutYTomarTokenAsync(client);

            var form = FormBase(token, "0", "1"); // RetiroLocal, MercadoPago
            form["CodigoTarjetaRegalo"] = "TS-TEST-PARCIAL-50";

            // Act
            var response = await client.PostAsync("/Checkout/FinalizarCompra", new FormUrlEncodedContent(form));

            // Assert
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal(urlPreferencia, response.Headers.Location?.ToString());
            _app.Payment.Verify(
                x => x.GenerarPreferenciaPagoAsync(It.IsAny<PedidoPagoDto>(), It.IsAny<CancellationToken>()),
                Times.Once);
            _app.CreacionPedido.Verify(x => x.EncolarConfirmacionPedido(It.IsAny<PedidoPagoDto>()), Times.Once);
            _app.Carrito.Verify(x => x.VaciarAsync(), Times.Never);
        }
    }
}
