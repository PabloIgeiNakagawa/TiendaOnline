using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;
using Xunit;

namespace TiendaOnline.Tests.Integration
{
    /// <summary>
    /// Gift cards de punta a punta contra la app real: compra online (transferencia
    /// con comprobante y MP), retorno y webhook de MP, consulta del dueño, y panel
    /// admin (listado enmascarado, detalle, emisión manual, anulación, montos y
    /// compras). Los servicios de tarjetas corren reales contra SQLite; solo se
    /// mockean las IO externas (MP, Cloudinary, email, settings).
    /// </summary>
    [Collection("Integracion")] // un host por vez: los hosts comparten App_Data/Serilog del proceso
    public class TarjetasRegaloIntegrationTests : IClassFixture<TestApp>
    {
        private readonly TestApp _app;

        public TarjetasRegaloIntegrationTests(TestApp app)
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

        private static int JobsDeTarjetaRegalo()
            => JobStorage.Current.GetMonitoringApi()
                .EnqueuedJobs("default", 0, int.MaxValue)
                .Count(j => j.Value.Job.Method.Name == "EnviarTarjetaRegaloAsync");

        // ------------------------------------------------------------------
        // Página pública y compra online
        // ------------------------------------------------------------------

        [Fact]
        public async Task GiftCard_Anonimo_MuestraPantallaPublicaConLogin()
        {
            _app.ResetMocks();
            var client = _app.CreateAnonymousClient();

            var response = await client.GetAsync("/gift-card");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Tarjetas de regalo", html);
            // El encoder HTML escapa los acentos: asert ASCII-seguro.
            Assert.Contains("para comprar", html);
            Assert.DoesNotContain("formComprarTarjeta", html);
        }

        [Fact]
        public async Task GiftCard_Logueado_MuestraFormularioConDenominacionesDelSeed()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-form@test.local").UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var response = await client.GetAsync("/gift-card");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("formComprarTarjeta", html);
            Assert.Contains("name=\"MontoTarjetaRegaloId\"", html);
            // Las 4 denominaciones sembradas por el boot están en el catálogo.
            Assert.Contains("data-monto=\"10000\"", html);
            Assert.Contains("data-monto=\"25000\"", html);
            Assert.Contains("data-monto=\"50000\"", html);
            Assert.Contains("data-monto=\"100000\"", html);
        }

        [Fact]
        public async Task GiftCard_CompraTransferencia_CreaCompraPendienteYRedirigeAInstrucciones()
        {
            _app.ResetMocks();
            _app.Settings.Setup(x => x.GetValue("Transferencia:Cbu", It.IsAny<string>())).Returns("0000003100010000000001");
            _app.Settings.Setup(x => x.GetValue("Transferencia:Alias", It.IsAny<string>())).Returns("TIENDA.TEST");
            _app.Settings.Setup(x => x.GetValue("Transferencia:Titular", It.IsAny<string>())).Returns("Tienda Online SA");
            var (usuario, montoId) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "giftcard-transfer@test.local");
                var m = TestDatabase.SeedMontoTarjetaRegalo(ctx, 12345m, orden: 90);
                return (u, m.MontoTarjetaRegaloId);
            });

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/gift-card")).Content.ReadAsStringAsync());
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["MontoTarjetaRegaloId"] = montoId.ToString(),
                ["Cantidad"] = "2",
                ["DestinatarioNombre"] = "Ana Destinataria",
                ["DestinatarioEmail"] = "ana-dest@test.local",
                ["Mensaje"] = "Feliz cumple",
                ["MetodoPagoId"] = ((int)MetodoPago.Transferencia).ToString()
            };

            var response = await client.PostAsync("/gift-card/comprar", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var location = response.Headers.Location?.ToString() ?? string.Empty;
            Assert.Contains("/gift-card/instrucciones/", location, StringComparison.OrdinalIgnoreCase);
            var compraId = int.Parse(location.Split('/').Last());

            var compra = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Single(c => c.CompraTarjetaRegaloId == compraId));
            Assert.Equal(usuario.UsuarioId, compra.UsuarioId);
            Assert.Equal(12345m, compra.MontoUnitario);
            Assert.Equal(2, compra.Cantidad);
            Assert.Equal(24690m, compra.Total);
            Assert.Equal(MetodoPago.Transferencia, compra.MetodoPago);
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente, compra.Estado);
            Assert.Equal("Ana Destinataria", compra.DestinatarioNombre);
            Assert.Equal("ana-dest@test.local", compra.DestinatarioEmail);
            Assert.Equal("Feliz cumple", compra.Mensaje);

            // Instrucciones con los datos bancarios de AppSettings y el form de comprobante.
            var instrucciones = await client.GetAsync($"/gift-card/instrucciones/{compraId}");
            Assert.Equal(HttpStatusCode.OK, instrucciones.StatusCode);
            var html = await instrucciones.Content.ReadAsStringAsync();
            Assert.Contains("0000003100010000000001", html);
            Assert.Contains("TIENDA.TEST", html);
            Assert.Contains("Tienda Online SA", html);
            Assert.Contains("name=\"archivo\"", html);
            Assert.Contains("multipart/form-data", html);

            // Ownership: otro usuario no ve las instrucciones de la compra ajena.
            var ajenoId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-transfer-ajeno@test.local").UsuarioId);
            var ajeno = await _app.CreateClientAs(ajenoId).GetAsync($"/gift-card/instrucciones/{compraId}");
            Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        }

        [Fact]
        public async Task GiftCard_CompraMercadoPago_RedirigeALaPreferencia()
        {
            _app.ResetMocks();
            const string urlPago = "https://mp.test/checkout/giftcard";
            _app.Payment
                .Setup(x => x.GenerarPreferenciaCompraTarjetaRegaloAsync(It.IsAny<CompraTarjetaRegaloPagoDto>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(urlPago);
            var (usuario, montoId) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "giftcard-mp@test.local");
                var m = TestDatabase.SeedMontoTarjetaRegalo(ctx, 23456m, orden: 91);
                return (u, m.MontoTarjetaRegaloId);
            });
            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/gift-card")).Content.ReadAsStringAsync());
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["MontoTarjetaRegaloId"] = montoId.ToString(),
                ["Cantidad"] = "1",
                ["DestinatarioNombre"] = "Beto",
                ["DestinatarioEmail"] = "beto-dest@test.local",
                ["MetodoPagoId"] = ((int)MetodoPago.MercadoPago).ToString()
            };

            var response = await client.PostAsync("/gift-card/comprar", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal(urlPago, response.Headers.Location?.ToString());
            _app.Payment.Verify(
                x => x.GenerarPreferenciaCompraTarjetaRegaloAsync(
                    It.Is<CompraTarjetaRegaloPagoDto>(c => c.Total == 23456m), It.IsAny<CancellationToken>()),
                Times.Once);
            var compra = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Single(c => c.UsuarioId == usuario.UsuarioId && c.DestinatarioEmail == "beto-dest@test.local"));
            Assert.Equal(EstadoCompraTarjetaRegalo.Pendiente, compra.Estado);
            Assert.Equal(MetodoPago.MercadoPago, compra.MetodoPago);
        }

        [Fact]
        public async Task GiftCard_SubirComprobante_AdjuntaUrlYRedirigeAInstrucciones()
        {
            _app.ResetMocks();
            const string url = "https://res.cloudinary.com/demo/Comprobantes/GiftCard-Compra.pdf";
            _app.Imagen
                .Setup(x => x.SubirComprobanteAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(url);
            var (usuario, compra) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "giftcard-comprobante@test.local");
                var c = TestDatabase.SeedCompraTarjetaRegalo(ctx, u, montoUnitario: 15000m, cantidad: 1,
                    metodoPago: MetodoPago.Transferencia);
                return (u, c);
            });
            var client = _app.CreateClientAs(usuario.UsuarioId);
            var token = ExtraerTokenAntiforgery(
                await (await client.GetAsync($"/gift-card/instrucciones/{compra.CompraTarjetaRegaloId}"))
                    .Content.ReadAsStringAsync());

            using var multipart = new MultipartFormDataContent();
            multipart.Add(new StringContent(token), "__RequestVerificationToken");
            var archivo = new ByteArrayContent(new byte[] { 0x25, 0x50, 0x44, 0x46 });
            archivo.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            multipart.Add(archivo, "archivo", "comprobante.pdf");

            var response = await client.PostAsync($"/gift-card/comprobante/{compra.CompraTarjetaRegaloId}", multipart);

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Contains($"/gift-card/instrucciones/{compra.CompraTarjetaRegaloId}",
                response.Headers.Location?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            _app.Imagen.Verify(
                x => x.SubirComprobanteAsync(It.IsAny<Stream>(),
                    $"GiftCard-Compra-{compra.CompraTarjetaRegaloId:D6}.pdf", It.IsAny<CancellationToken>()),
                Times.Once);
            var urlGuardada = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Where(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .Select(c => c.ComprobanteUrl)
                .Single());
            Assert.Equal(url, urlGuardada);
        }

        [Fact]
        public async Task GiftCard_PagoExitoso_Aprobado_ConfirmaCompraYMuestraAprobado()
        {
            _app.ResetMocks();
            var (usuario, compra) = _app.WithDb(ctx =>
            {
                var u = TestDatabase.SeedUsuario(ctx, "giftcard-pago-ok@test.local");
                var c = TestDatabase.SeedCompraTarjetaRegalo(ctx, u, montoUnitario: 15000m, cantidad: 2,
                    metodoPago: MetodoPago.MercadoPago);
                return (u, c);
            });
            _app.Payment
                .Setup(x => x.ObtenerDetallesPagoAsync("777", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new InfoPagoDto
                {
                    Estado = "approved",
                    MontoPagado = 30000m,
                    TransaccionId = "MP-777",
                    ExternalReference = $"GIFTCARD-{compra.CompraTarjetaRegaloId}"
                });

            var client = _app.CreateClientAs(usuario.UsuarioId);
            var response = await client.GetAsync(
                $"/gift-card/pago-exitoso?payment_id=777&external_reference=GIFTCARD-{compra.CompraTarjetaRegaloId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Pago aprobado", html);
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
        }

        [Fact]
        public async Task GiftCard_PagoExitosoSinConfirmar_MuestraRevision()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-pago-revision@test.local").UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var response = await client.GetAsync("/gift-card/pago-exitoso");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Estamos confirmando tu pago", html);
        }

        // ------------------------------------------------------------------
        // Mis tarjetas (ownership)
        // ------------------------------------------------------------------

        [Fact]
        public async Task GiftCard_MisTarjetas_SoloMuestraLasPropias()
        {
            _app.ResetMocks();
            var ids = _app.WithDb(ctx =>
            {
                var duenio = TestDatabase.SeedUsuario(ctx, "giftcard-mias-duenio@test.local");
                var ajeno = TestDatabase.SeedUsuario(ctx, "giftcard-mias-ajeno@test.local");
                TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 5000m, comprador: duenio,
                    destinatarioEmail: "dest-propia@test.local", codigo: "TS-GGGG-HHHH-JJJJ");
                TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 6000m, comprador: ajeno,
                    destinatarioEmail: "dest-ajena@test.local", codigo: "TS-KKKK-LLLL-MMMM",
                    fechaEmision: DateTime.Now.AddMinutes(-5));
                var compraPropia = TestDatabase.SeedCompraTarjetaRegalo(ctx, duenio);
                var compraAjena = TestDatabase.SeedCompraTarjetaRegalo(ctx, ajeno);
                return (duenio.UsuarioId, PropiaId: compraPropia.CompraTarjetaRegaloId, AjenaId: compraAjena.CompraTarjetaRegaloId);
            });

            var client = _app.CreateClientAs(ids.UsuarioId);
            var response = await client.GetAsync("/gift-card/mis-tarjetas");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("TS-GGGG-HHHH-JJJJ", html);
            Assert.Contains("dest-propia@test.local", html);
            Assert.Contains($"#{ids.PropiaId:D6}", html);
            Assert.DoesNotContain("TS-KKKK-LLLL-MMMM", html);
            Assert.DoesNotContain("dest-ajena@test.local", html);
            Assert.DoesNotContain($"#{ids.AjenaId:D6}", html);

            var anonimo = await _app.CreateAnonymousClient().GetAsync("/gift-card/mis-tarjetas");
            Assert.Equal(HttpStatusCode.Unauthorized, anonimo.StatusCode);
        }

        // ------------------------------------------------------------------
        // Panel admin
        // ------------------------------------------------------------------

        [Fact]
        public async Task AdminGiftCard_UsuarioComun_403()
        {
            _app.ResetMocks();
            var usuarioId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-admin-403@test.local").UsuarioId);
            var client = _app.CreateClientAs(usuarioId);

            var get = await client.GetAsync("/admin/tarjetas-regalo");
            var post = await client.PostAsync("/admin/tarjetas-regalo/Anular/1",
                new FormUrlEncodedContent(new Dictionary<string, string>()));

            Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
            // Por rol debe salir 403, no un 400 de antiforgery.
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        }

        [Fact]
        public async Task AdminGiftCard_Listado_MuestraCodigoEnmascaradoYNoElCompleto()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-listado@test.local", Rol.Administrador);
                TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 7000m,
                    destinatarioEmail: "listado-dest@test.local", codigo: "TS-ABCD-EFGH-JKLM");
                return admin.UsuarioId;
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var response = await client.GetAsync("/admin/tarjetas-regalo");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("TS-****-****-JKLM", html);
            Assert.DoesNotContain("TS-ABCD-EFGH-JKLM", html);
            // El listado entra en el bottom sheet de filtros mobile.
            Assert.Contains("offcanvas-md offcanvas-bottom filtros-panel", html);
        }

        [Fact]
        public async Task AdminGiftCard_Detalle_MuestraCodigoCompletoConBotonCopiar()
        {
            _app.ResetMocks();
            var (adminId, tarjetaId) = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-detalle@test.local", Rol.Administrador);
                var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 8000m,
                    destinatarioEmail: "detalle-dest@test.local", codigo: "TS-NNNN-PPPP-QQQQ");
                return (admin.UsuarioId, tarjeta.TarjetaRegaloId);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var response = await client.GetAsync($"/admin/tarjetas-regalo/{tarjetaId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("TS-NNNN-PPPP-QQQQ", html);
            Assert.Contains("data-valor=\"TS-NNNN-PPPP-QQQQ\"", html);
        }

        [Fact]
        public async Task AdminGiftCard_EmitirManual_CreaTarjetaConVencimientoFinDeDiaYEncolaEventoYEmail()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-admin-emitir@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var pagina = await client.GetAsync("/admin/tarjetas-regalo/Emitir");
            Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
            var token = ExtraerTokenAntiforgery(await pagina.Content.ReadAsStringAsync());

            var jobsAntes = JobsDeTarjetaRegalo();
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Monto"] = "15000",
                ["DestinatarioNombre"] = "Carlos Manual",
                ["DestinatarioEmail"] = "carlos-manual@test.local",
                ["Mensaje"] = "Gracias",
                ["FechaVencimiento"] = "2027-01-15"
            };

            var response = await client.PostAsync("/admin/tarjetas-regalo/Emitir", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var location = response.Headers.Location?.ToString() ?? string.Empty;
            Assert.StartsWith("/admin/tarjetas-regalo/", location, StringComparison.OrdinalIgnoreCase);
            var tarjetaId = int.Parse(location.Split('/').Last());

            var tarjeta = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Single(t => t.TarjetaRegaloId == tarjetaId));
            Assert.Equal(15000m, tarjeta.MontoInicial);
            Assert.Equal(15000m, tarjeta.Saldo);
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjeta.Estado);
            Assert.Equal(OrigenTarjetaRegalo.Manual, tarjeta.Origen);
            Assert.Null(tarjeta.CompradorUsuarioId);
            Assert.Equal("Carlos Manual", tarjeta.DestinatarioNombre);
            Assert.Equal("carlos-manual@test.local", tarjeta.DestinatarioEmail);
            Assert.Equal("Gracias", tarjeta.Mensaje);
            // La fecha elegida en el calendario vale hasta el final de ese día.
            Assert.Equal(new DateTime(2027, 1, 16).AddTicks(-1), tarjeta.FechaVencimiento);
            Assert.True(CodigoTarjetaRegalo.Normalizar(tarjeta.Codigo) == tarjeta.Codigo);

            var evento = _app.WithDb(ctx => ctx.EventosOutbox.AsNoTracking()
                .Single(e => e.Tipo == EventosTesoreria.TarjetaRegaloEmitida
                    && e.Payload.Contains($"\"tarjetaRegaloId\":{tarjetaId}")));
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("compraTarjetaRegaloId").ValueKind);
            Assert.Equal(15000m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal(EventosTesoreria.MetodoCortesia, raiz.GetProperty("metodoPago").GetString());
            Assert.True(raiz.GetProperty("cortesia").GetBoolean());

            Assert.Equal(jobsAntes + 1, JobsDeTarjetaRegalo());
        }

        [Fact]
        public async Task AdminGiftCard_EmitirManual_MontoInvalido_ReRenderizaSinCrear()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-admin-emitir-malo@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/admin/tarjetas-regalo/Emitir"))
                .Content.ReadAsStringAsync());
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Monto"] = "0",
                ["DestinatarioNombre"] = "Sin Monto",
                ["DestinatarioEmail"] = "sin-monto@test.local"
            };

            var response = await client.PostAsync("/admin/tarjetas-regalo/Emitir", new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Emitir tarjeta de regalo", html);
            var existe = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Any(t => t.DestinatarioEmail == "sin-monto@test.local"));
            Assert.False(existe);
        }

        [Fact]
        public async Task AdminGiftCard_Anular_SaldoCompleto_AnulaDejaMovimientoYEvento()
        {
            _app.ResetMocks();
            var (adminId, tarjetaId) = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-anula@test.local", Rol.Administrador);
                var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 5000m,
                    destinatarioEmail: "anula-dest@test.local", codigo: "TS-PQRS-TUVW-XYZ2");
                return (admin.UsuarioId, tarjeta.TarjetaRegaloId);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync($"/admin/tarjetas-regalo/{tarjetaId}"))
                .Content.ReadAsStringAsync());

            var response = await client.PostAsync($"/admin/tarjetas-regalo/Anular/{tarjetaId}",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var tarjeta = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Single(t => t.TarjetaRegaloId == tarjetaId));
            Assert.Equal(EstadoTarjetaRegalo.Anulada, tarjeta.Estado);
            Assert.Equal(0m, tarjeta.Saldo);

            var movimiento = _app.WithDb(ctx => ctx.MovimientosTarjetaRegalo.AsNoTracking()
                .Single(m => m.TarjetaRegaloId == tarjetaId && m.Tipo == TipoMovimientoTarjetaRegalo.Anulacion));
            Assert.Equal(5000m, movimiento.Monto);
            Assert.Equal(0m, movimiento.SaldoResultante);

            var evento = _app.WithDb(ctx => ctx.EventosOutbox.AsNoTracking()
                .Single(e => e.Tipo == EventosTesoreria.TarjetaRegaloAnulada
                    && e.Payload.Contains($"\"tarjetaRegaloId\":{tarjetaId}")));
            using var payload = JsonDocument.Parse(evento.Payload);
            Assert.Equal(5000m, payload.RootElement.GetProperty("monto").GetDecimal());
        }

        [Fact]
        public async Task AdminGiftCard_Anular_SaldoParcial_FlashErrorYSinCambios()
        {
            _app.ResetMocks();
            var (adminId, tarjetaId) = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-anula-parcial@test.local", Rol.Administrador);
                var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 10000m, saldo: 4000m,
                    destinatarioEmail: "anula-parcial@test.local", codigo: "TS-DDDD-EEEE-FFFF");
                return (admin.UsuarioId, tarjeta.TarjetaRegaloId);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            // El detalle no ofrece el botón Anular con saldo parcial: el token sale de otro form admin.
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/admin/tarjetas-regalo/Emitir"))
                .Content.ReadAsStringAsync());

            var response = await client.PostAsync($"/admin/tarjetas-regalo/Anular/{tarjetaId}",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var tarjeta = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Single(t => t.TarjetaRegaloId == tarjetaId));
            Assert.Equal(EstadoTarjetaRegalo.Activa, tarjeta.Estado);
            Assert.Equal(4000m, tarjeta.Saldo);
            var hayEvento = _app.WithDb(ctx => ctx.EventosOutbox.AsNoTracking()
                .Any(e => e.Tipo == EventosTesoreria.TarjetaRegaloAnulada
                    && e.Payload.Contains($"\"tarjetaRegaloId\":{tarjetaId}")));
            Assert.False(hayEvento);

            // El flash viaja al redirect: el detalle muestra el motivo amable.
            var detalle = await client.GetAsync($"/admin/tarjetas-regalo/{tarjetaId}");
            var html = await detalle.Content.ReadAsStringAsync();
            Assert.Contains("sin perder el saldo", html);
        }

        [Fact]
        public async Task AdminGiftCard_Montos_CrearYEditarDenominacion()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
                TestDatabase.SeedUsuario(ctx, "giftcard-admin-montos@test.local", Rol.Administrador).UsuarioId);
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var pagina = await client.GetAsync("/admin/tarjetas-regalo/Montos");
            Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
            var token = ExtraerTokenAntiforgery(await pagina.Content.ReadAsStringAsync());

            var crear = await client.PostAsync("/admin/tarjetas-regalo/CrearMonto",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["Monto"] = "54321",
                    ["Orden"] = "7"
                }));

            Assert.Equal(HttpStatusCode.Found, crear.StatusCode);
            var denominacion = _app.WithDb(ctx => ctx.MontosTarjetaRegalo.AsNoTracking()
                .Single(m => m.Monto == 54321m));
            Assert.True(denominacion.Activo);
            Assert.Equal(7, denominacion.Orden);

            var editar = await client.PostAsync("/admin/tarjetas-regalo/EditarMonto",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token,
                    ["MontoTarjetaRegaloId"] = denominacion.MontoTarjetaRegaloId.ToString(),
                    ["Monto"] = "54321",
                    ["Activo"] = "false",
                    ["Orden"] = "3"
                }));

            Assert.Equal(HttpStatusCode.Found, editar.StatusCode);
            var editada = _app.WithDb(ctx => ctx.MontosTarjetaRegalo.AsNoTracking()
                .Single(m => m.MontoTarjetaRegaloId == denominacion.MontoTarjetaRegaloId));
            Assert.False(editada.Activo);
            Assert.Equal(3, editada.Orden);
        }

        [Fact]
        public async Task AdminGiftCard_Compras_FiltraPorEstado()
        {
            _app.ResetMocks();
            var adminId = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-compras@test.local", Rol.Administrador);
                var comprador = TestDatabase.SeedUsuario(ctx, "giftcard-admin-compras-comprador@test.local");
                TestDatabase.SeedCompraTarjetaRegalo(ctx, comprador,
                    destinatarioEmail: "compra-filtro-pagada@test.local", estado: EstadoCompraTarjetaRegalo.Pagada);
                TestDatabase.SeedCompraTarjetaRegalo(ctx, comprador,
                    destinatarioEmail: "compra-filtro-pendiente@test.local", estado: EstadoCompraTarjetaRegalo.Pendiente);
                return admin.UsuarioId;
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });

            var response = await client.GetAsync("/admin/tarjetas-regalo/Compras?estado=Pagada");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("compra-filtro-pagada@test.local", html);
            Assert.DoesNotContain("compra-filtro-pendiente@test.local", html);
        }

        [Fact]
        public async Task AdminGiftCard_AprobarCompraTransferencia_EmiteTarjetasEncolaEventoYEmail()
        {
            _app.ResetMocks();
            var (adminId, compra) = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-aprueba@test.local", Rol.Administrador);
                var comprador = TestDatabase.SeedUsuario(ctx, "giftcard-comprador@test.local");
                var c = TestDatabase.SeedCompraTarjetaRegalo(ctx, comprador, montoUnitario: 15000m, cantidad: 2,
                    metodoPago: MetodoPago.Transferencia,
                    comprobanteUrl: "https://res.cloudinary.com/demo/Comprobantes/c.pdf");
                return (admin.UsuarioId, c);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var pagina = await client.GetAsync("/admin/tarjetas-regalo/Compras");
            Assert.Equal(HttpStatusCode.OK, pagina.StatusCode);
            var html = await pagina.Content.ReadAsStringAsync();
            Assert.Contains($"AprobarCompra/{compra.CompraTarjetaRegaloId}", html);
            var token = ExtraerTokenAntiforgery(html);
            var jobsAntes = JobsDeTarjetaRegalo();

            var response = await client.PostAsync($"/admin/tarjetas-regalo/AprobarCompra/{compra.CompraTarjetaRegaloId}",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var estado = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Where(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .Select(c => c.Estado)
                .Single());
            Assert.Equal(EstadoCompraTarjetaRegalo.Pagada, estado);

            var tarjetas = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Where(t => t.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .ToList());
            Assert.Equal(2, tarjetas.Count);
            Assert.Equal(2, tarjetas.Select(t => t.Codigo).Distinct().Count());
            Assert.All(tarjetas, t =>
            {
                Assert.Equal(15000m, t.MontoInicial);
                Assert.Equal(15000m, t.Saldo);
                Assert.Equal(EstadoTarjetaRegalo.Activa, t.Estado);
                Assert.Equal(OrigenTarjetaRegalo.Compra, t.Origen);
                Assert.Equal("destinatario@test.local", t.DestinatarioEmail);
                Assert.Equal(t.Codigo, CodigoTarjetaRegalo.Normalizar(t.Codigo));
            });
            Assert.Equal(jobsAntes + 1, JobsDeTarjetaRegalo());

            var evento = _app.WithDb(ctx => ctx.EventosOutbox.AsNoTracking()
                .Single(e => e.Tipo == EventosTesoreria.TarjetaRegaloEmitida
                    && e.Payload.Contains($"\"compraTarjetaRegaloId\":{compra.CompraTarjetaRegaloId}")));
            using var payload = JsonDocument.Parse(evento.Payload);
            var raiz = payload.RootElement;
            Assert.Equal(30000m, raiz.GetProperty("monto").GetDecimal());
            Assert.Equal("Transferencia", raiz.GetProperty("metodoPago").GetString());
            Assert.False(raiz.GetProperty("cortesia").GetBoolean());
            Assert.Equal(JsonValueKind.Null, raiz.GetProperty("tarjetaRegaloId").ValueKind);
        }

        [Fact]
        public async Task AdminGiftCard_RechazarCompraTransferencia_MarcaRechazadaSinEmitir()
        {
            _app.ResetMocks();
            var (adminId, compra) = _app.WithDb(ctx =>
            {
                var admin = TestDatabase.SeedUsuario(ctx, "giftcard-admin-rechaza@test.local", Rol.Administrador);
                var comprador = TestDatabase.SeedUsuario(ctx, "giftcard-rechaza-comprador@test.local");
                var c = TestDatabase.SeedCompraTarjetaRegalo(ctx, comprador, montoUnitario: 25000m, cantidad: 1,
                    metodoPago: MetodoPago.Transferencia,
                    comprobanteUrl: "https://res.cloudinary.com/demo/Comprobantes/rechaza.pdf");
                return (admin.UsuarioId, c);
            });
            var client = _app.CreateClientAs(adminId, new[] { "Administrador" });
            var token = ExtraerTokenAntiforgery(await (await client.GetAsync("/admin/tarjetas-regalo/Compras"))
                .Content.ReadAsStringAsync());
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["motivo"] = "Comprobante ilegible"
            };

            var response = await client.PostAsync($"/admin/tarjetas-regalo/RechazarCompra/{compra.CompraTarjetaRegaloId}",
                new FormUrlEncodedContent(form));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var estado = _app.WithDb(ctx => ctx.ComprasTarjetaRegalo.AsNoTracking()
                .Where(c => c.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId)
                .Select(c => c.Estado)
                .Single());
            Assert.Equal(EstadoCompraTarjetaRegalo.Rechazada, estado);
            var tarjetas = _app.WithDb(ctx => ctx.TarjetasRegalo.AsNoTracking()
                .Count(t => t.CompraTarjetaRegaloId == compra.CompraTarjetaRegaloId));
            Assert.Equal(0, tarjetas);
        }
    }
}
