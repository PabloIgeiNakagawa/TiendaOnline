using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Tesoreria.Application.Conciliacion;
using Tesoreria.Application.Eventos;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Integration
{
    /// <summary>
    /// API de conciliación contra la app real: import multipart con la clave
    /// compartida, matching de un pago que entró por el outbox y arqueo de caja.
    /// Un lote inválido no deja nada en la base.
    /// </summary>
    public class ConciliacionApiIntegrationTests : IClassFixture<TestApp>
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly TestApp _app;

        public ConciliacionApiIntegrationTests(TestApp app) => _app = app;

        private static MultipartFormDataContent Formulario(string contenido, string nombre = "extracto.csv")
        {
            var formulario = new MultipartFormDataContent();
            var archivo = new ByteArrayContent(Encoding.UTF8.GetBytes(contenido));
            archivo.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            formulario.Add(archivo, "archivo", nombre);
            return formulario;
        }

        private static string CsvMercadoPago(params (string Fecha, string Referencia, string Monto)[] filas)
            => "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\n"
               + string.Join('\n', filas.Select(f => $"{f.Fecha},{f.Referencia},{f.Monto}"));

        private static EventoEntranteDto EventoPago(
            int pedidoId, string transaccion, decimal monto, DateTime fecha)
            => new(
                Guid.NewGuid(),
                TiposEventoTesoreria.PagoAprobado,
                fecha,
                JsonSerializer.SerializeToElement(new
                {
                    pedidoId,
                    metodoPago = "MercadoPago",
                    monto,
                    subtotal = monto,
                    costoEnvio = 0m,
                    fecha,
                    transaccionPagoId = transaccion
                }, Json));

        [Fact]
        public async Task Importar_ArchivoValido_RespondeOkYPersisteElLote()
        {
            using var client = _app.CreateClienteAutenticado();
            using var formulario = Formulario(CsvMercadoPago(
                ("2026-12-01", "IT-LOTE-1", "1000.00"),
                ("2026-12-02", "IT-LOTE-2", "1500.00")), "lote-it.csv");

            var response = await client.PostAsync(
                "/api/conciliacion/importaciones?formato=mercadoPago", formulario);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var resultado = await response.Content.ReadFromJsonAsync<ResultadoImportacionDto>();
            Assert.NotNull(resultado);
            Assert.True(resultado.Importado);
            Assert.Equal(2, resultado.FilasImportadas);
            Assert.NotNull(resultado.ImportacionId);

            var resumen = await client.GetFromJsonAsync<ResumenConciliacionDto>("/api/conciliacion/resumen");
            Assert.NotNull(resumen);
            Assert.Contains(resumen.Importaciones, i => i.NombreArchivo == "lote-it.csv");
            Assert.Contains(resumen.Movimientos, m => m.ReferenciaExterna == "IT-LOTE-1");
        }

        [Fact]
        public async Task Importar_SinApiKey_RespondeNoAutorizado()
        {
            using var client = _app.CreateClient();
            using var formulario = Formulario(CsvMercadoPago(("2026-12-01", "IT-401", "10.00")));

            var response = await client.PostAsync(
                "/api/conciliacion/importaciones?formato=mercadoPago", formulario);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Importar_FormatoDesconocido_RespondeBadRequest()
        {
            using var client = _app.CreateClienteAutenticado();
            using var formulario = Formulario(CsvMercadoPago(("2026-12-01", "IT-FORMATO", "10.00")));

            var response = await client.PostAsync(
                "/api/conciliacion/importaciones?formato=otro", formulario);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Contains("Formato desconocido", error.RootElement.GetProperty("error").GetString());
        }

        [Fact]
        public async Task Importar_ArchivoInvalido_RespondeBadRequestConLaLineaYNoGraba()
        {
            using var client = _app.CreateClienteAutenticado();
            using var formulario = Formulario(CsvMercadoPago(
                ("2026-12-01", "IT-INVALIDO-1", "10.00"),
                ("2026-12-02", "IT-INVALIDO-2", "no-es-un-monto")), "lote-invalido.csv");

            var response = await client.PostAsync(
                "/api/conciliacion/importaciones?formato=mercadoPago", formulario);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var resultado = await response.Content.ReadFromJsonAsync<ResultadoImportacionDto>();
            Assert.NotNull(resultado);
            Assert.False(resultado.Importado);
            Assert.Equal(3, resultado.Errores[0].Linea);

            var resumen = await client.GetFromJsonAsync<ResumenConciliacionDto>("/api/conciliacion/resumen");
            Assert.NotNull(resumen);
            Assert.DoesNotContain(resumen.Importaciones, i => i.NombreArchivo == "lote-invalido.csv");
            Assert.DoesNotContain(resumen.Movimientos, m => m.ReferenciaExterna == "IT-INVALIDO-1");
        }

        [Fact]
        public async Task Flujo_PagoDelOutboxImportacionYConciliacion_QuedaConciliado()
        {
            using var client = _app.CreateClienteAutenticado();
            var fecha = new DateTime(2026, 12, 2, 10, 0, 0);

            var evento = await client.PostAsJsonAsync(
                "/api/eventos", EventoPago(9001, "IT-FLUJO-1", 4321m, fecha));
            Assert.Equal(HttpStatusCode.OK, evento.StatusCode);

            using var formulario = Formulario(
                CsvMercadoPago(("2026-12-02", "IT-FLUJO-1", "4321.00")), "lote-flujo.csv");

            var importacion = await client.PostAsync(
                "/api/conciliacion/importaciones?formato=mercadoPago", formulario);
            Assert.Equal(HttpStatusCode.OK, importacion.StatusCode);

            var conciliacion = await client.PostAsJsonAsync("/api/conciliacion/conciliar", new { });
            Assert.Equal(HttpStatusCode.OK, conciliacion.StatusCode);

            var resumen = await client.GetFromJsonAsync<ResumenConciliacionDto>("/api/conciliacion/resumen");
            Assert.NotNull(resumen);

            var movimiento = Assert.Single(
                resumen.Movimientos, m => m.ReferenciaExterna == "IT-FLUJO-1");

            Assert.Equal("Conciliado", movimiento.Estado);
            Assert.NotNull(movimiento.PagoRegistradoId);
            Assert.Equal(4321m, movimiento.MontoEsperado);
            Assert.Equal(0m, movimiento.Diferencia);
        }

        [Fact]
        public async Task Arqueo_InvalidoRespondeBadRequest_ValidoRespondeOk()
        {
            using var client = _app.CreateClienteAutenticado();

            var invalido = await client.PostAsJsonAsync("/api/conciliacion/arqueos", new
            {
                fecha = new DateTime(2026, 12, 1),
                montoContado = -1m,
                observacion = "no puede ser"
            });

            Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);

            var valido = await client.PostAsJsonAsync("/api/conciliacion/arqueos", new
            {
                fecha = DateTime.Today,
                montoContado = 0m,
                observacion = "arqueo de prueba"
            });

            Assert.Equal(HttpStatusCode.OK, valido.StatusCode);

            var resultado = await valido.Content.ReadFromJsonAsync<ResultadoArqueoDto>();
            Assert.NotNull(resultado);
            Assert.True(resultado.Conciliado);
            Assert.Equal(0m, resultado.Diferencia);
        }
    }
}
