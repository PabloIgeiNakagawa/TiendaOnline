using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TiendaOnline.Application.Common.Settings;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Outbox;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Outbox
{
    /// <summary>
    /// Publicador del outbox: el ACK marca el evento como publicado, el fallo lo
    /// deja pendiente con su intento y error, y un evento roto no frena al resto
    /// del lote. La entrega es "al menos una vez": el consumidor deduplica.
    /// </summary>
    public class OutboxPublisherServiceTests
    {
        private const string PayloadValido = "{\"pedidoId\":7,\"metodoPago\":\"MercadoPago\",\"monto\":1500}";

        private static OutboxPublisherService Sut(
            TiendaContext ctx,
            HttpMessageHandler handler,
            string baseUrl = "https://tesoreria.test/",
            string apiKey = "clave-test")
            => new(ctx,
                new HttpClientFactoryFalso(handler),
                Options.Create(new TesoreriaSettings { BaseUrl = baseUrl, ApiKey = apiKey }),
                NullLogger<OutboxPublisherService>.Instance);

        private static EventoOutbox SeedEvento(
            TiendaContext ctx,
            DateTime? publicadoEn = null,
            string tipo = EventosTesoreria.PagoAprobado,
            string payload = PayloadValido,
            int intentos = 0,
            string? ultimoError = null)
        {
            var evento = new EventoOutbox
            {
                Tipo = tipo,
                Payload = payload,
                PublicadoEn = publicadoEn,
                Intentos = intentos,
                UltimoError = ultimoError
            };
            ctx.EventosOutbox.Add(evento);
            ctx.SaveChanges();
            return evento;
        }

        [Fact]
        public async Task Publicar_Pendiente_EnviaYMarcaPublicado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var evento = SeedEvento(ctx);
            var handler = new HandlerFalso();
            handler.Responder(_ => new HttpResponseMessage(HttpStatusCode.OK));

            await Sut(ctx, handler).PublicarPendientesAsync();

            var llamada = Assert.Single(handler.Llamadas);
            Assert.Equal(HttpMethod.Post, llamada.Metodo);
            Assert.Equal("https://tesoreria.test/api/eventos", llamada.Url);
            Assert.Equal("clave-test", llamada.ApiKey);
            Assert.Contains("\"tipo\":\"pago.aprobado\"", llamada.Body);
            Assert.Contains("\"pedidoId\":7", llamada.Body);

            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.NotNull(fila.PublicadoEn);
            Assert.Equal(0, fila.Intentos);
            Assert.Null(fila.UltimoError);
        }

        [Fact]
        public async Task Publicar_RespuestaError_MantienePendienteYRegistraIntento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx);
            var handler = new HandlerFalso();
            handler.Responder(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("storage caído")
            });

            await Sut(ctx, handler).PublicarPendientesAsync();

            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Null(fila.PublicadoEn);
            Assert.Equal(1, fila.Intentos);
            Assert.Contains("503", fila.UltimoError);
            Assert.Contains("storage caído", fila.UltimoError);
        }

        [Fact]
        public async Task Publicar_ExcepcionDeRed_MantienePendienteYRegistraIntento()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx);
            var handler = new HandlerFalso();
            handler.Responder(_ => throw new HttpRequestException("connection refused"));

            await Sut(ctx, handler).PublicarPendientesAsync();

            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Null(fila.PublicadoEn);
            Assert.Equal(1, fila.Intentos);
            Assert.Contains("connection refused", fila.UltimoError);
        }

        [Fact]
        public async Task Publicar_UnEventoFallaYOtroSale_NoBloqueaElLote()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var primero = SeedEvento(ctx);
            var segundo = SeedEvento(ctx);
            var handler = new HandlerFalso();
            handler.Responder(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
            handler.Responder(_ => new HttpResponseMessage(HttpStatusCode.OK));

            await Sut(ctx, handler).PublicarPendientesAsync();

            Assert.Equal(2, handler.Llamadas.Count);

            using var verify = db.CreateContext();
            var filas = await verify.EventosOutbox.AsNoTracking()
                .OrderBy(e => e.EventoOutboxId).ToListAsync();
            Assert.Null(filas[0].PublicadoEn);
            Assert.Equal(1, filas[0].Intentos);
            Assert.NotNull(filas[1].PublicadoEn);
        }

        [Fact]
        public async Task Publicar_SinBaseUrl_NoHaceRequestsYDejaPendientes()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx);
            var handler = new HandlerFalso();

            await Sut(ctx, handler, baseUrl: "").PublicarPendientesAsync();

            Assert.Empty(handler.Llamadas);
            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Null(fila.PublicadoEn);
            Assert.Equal(0, fila.Intentos);
        }

        [Fact]
        public async Task Publicar_YaPublicado_NoReenvia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx, publicadoEn: DateTime.Now.AddMinutes(-5));
            var handler = new HandlerFalso();

            await Sut(ctx, handler).PublicarPendientesAsync();

            Assert.Empty(handler.Llamadas);
        }

        [Fact]
        public async Task Publicar_Http400TrasElCap_NoSeReintenta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(
                ctx,
                intentos: OutboxPublisherService.IntentosMaximosAntesDeDescartar,
                ultimoError: "HTTP 400: tipo_desconocido");
            var handler = new HandlerFalso();

            await Sut(ctx, handler).PublicarPendientesAsync();

            Assert.Empty(handler.Llamadas);
            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Null(fila.PublicadoEn);
            Assert.Equal(OutboxPublisherService.IntentosMaximosAntesDeDescartar, fila.Intentos);
            Assert.Contains("HTTP 400", fila.UltimoError);
        }

        [Fact]
        public async Task Publicar_Http503TrasElCap_SigueReintentando()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx, intentos: 10, ultimoError: "HTTP 503: storage caído");
            var handler = new HandlerFalso();
            handler.Responder(_ => new HttpResponseMessage(HttpStatusCode.OK));

            await Sut(ctx, handler).PublicarPendientesAsync();

            Assert.Single(handler.Llamadas);
            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.NotNull(fila.PublicadoEn);
        }

        [Fact]
        public async Task Publicar_SinApiKey_NoHaceRequestsYDejaPendientes()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            SeedEvento(ctx);
            var handler = new HandlerFalso();

            await Sut(ctx, handler, apiKey: "").PublicarPendientesAsync();

            Assert.Empty(handler.Llamadas);
            using var verify = db.CreateContext();
            var fila = await verify.EventosOutbox.AsNoTracking().SingleAsync();
            Assert.Null(fila.PublicadoEn);
            Assert.Equal(0, fila.Intentos);
        }

        private sealed class HttpClientFactoryFalso : IHttpClientFactory
        {
            private readonly HttpMessageHandler _handler;

            public HttpClientFactoryFalso(HttpMessageHandler handler) => _handler = handler;

            public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
        }

        private sealed class HandlerFalso : HttpMessageHandler
        {
            private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _respuestas = new();

            public List<Llamada> Llamadas { get; } = new();

            public void Responder(Func<HttpRequestMessage, HttpResponseMessage> respuesta)
                => _respuestas.Enqueue(respuesta);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                var apiKey = request.Headers.TryGetValues("X-Api-Key", out var valores)
                    ? valores.FirstOrDefault()
                    : null;

                Llamadas.Add(new Llamada(request.Method, request.RequestUri?.ToString(), apiKey, body));

                if (_respuestas.Count == 0)
                    throw new InvalidOperationException("Request inesperado: no hay respuesta configurada.");

                return _respuestas.Dequeue()(request);
            }
        }

        private sealed record Llamada(HttpMethod Metodo, string? Url, string? ApiKey, string Body);
    }
}
