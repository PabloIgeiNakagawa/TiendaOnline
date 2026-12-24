using System.Text.Json;
using Tesoreria.Application.Contabilidad;
using Tesoreria.Application.Eventos;

namespace Tesoreria.Tests.Application
{
    /// <summary>
    /// El contrato con la tienda viaja por strings (tipo de evento, método de
    /// pago, motivo de reembolso): el espejo duplicado no lo valida el compilador,
    /// así que estos literales son la alarma si un lado cambia sin el otro.
    /// </summary>
    public class ContratoDeEventosTests
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        [Fact]
        public void TiposDeEvento_SonLosQuePublicaLaTienda()
        {
            Assert.Equal("pago.aprobado", TiposEventoTesoreria.PagoAprobado);
            Assert.Equal("pago.reembolsado", TiposEventoTesoreria.PagoReembolsado);
            Assert.Equal("tarjeta-regalo.emitida", TiposEventoTesoreria.TarjetaRegaloEmitida);
            Assert.Equal("tarjeta-regalo.anulada", TiposEventoTesoreria.TarjetaRegaloAnulada);
        }

        [Fact]
        public void MetodosDePago_SonLosQuePublicaLaTienda()
        {
            Assert.Equal(
                new[] { "Efectivo", "MercadoPago", "TarjetaRegalo", "Transferencia" },
                ContabilizadorDeEventos.MetodosDePagoValidos.OrderBy(m => m, StringComparer.Ordinal));
        }

        [Fact]
        public void MotivosDeReembolso_SonLosQuePublicaLaTienda()
        {
            Assert.Equal(
                new[] { "cancelacion", "devolucion_mp" },
                ContabilizadorDeEventos.MotivosDeReembolsoValidos.OrderBy(m => m, StringComparer.Ordinal));
        }

        [Fact]
        public void MetodoDeCortesia_EsElQuePublicaLaTienda()
        {
            Assert.Equal("Cortesia", ContabilizadorDeEventos.MetodoCortesia);
            Assert.DoesNotContain(ContabilizadorDeEventos.MetodoCortesia, ContabilizadorDeEventos.MetodosDePagoValidos);
        }

        [Fact]
        public void PayloadDeEmision_DeserializaElJsonCamelCaseDeLaTienda()
        {
            const string json = """
                {
                  "compraTarjetaRegaloId": 7,
                  "tarjetaRegaloId": null,
                  "monto": 25000,
                  "metodoPago": "Transferencia",
                  "fecha": "2026-12-20T10:00:00",
                  "cortesia": false
                }
                """;

            var evento = JsonSerializer.Deserialize<TarjetaRegaloEmitidaEvento>(json, Json)!;

            Assert.Equal(7, evento.CompraTarjetaRegaloId);
            Assert.Null(evento.TarjetaRegaloId);
            Assert.Equal(25000m, evento.Monto);
            Assert.Equal("Transferencia", evento.MetodoPago);
            Assert.False(evento.Cortesia);
        }

        [Fact]
        public void PayloadDeAnulacion_DeserializaElJsonCamelCaseDeLaTienda()
        {
            const string json = """
                {
                  "tarjetaRegaloId": 12,
                  "monto": 10000,
                  "fecha": "2026-12-20T10:00:00"
                }
                """;

            var evento = JsonSerializer.Deserialize<TarjetaRegaloAnuladaEvento>(json, Json)!;

            Assert.Equal(12, evento.TarjetaRegaloId);
            Assert.Equal(10000m, evento.Monto);
        }

        [Fact]
        public void PayloadDePagoConTarjetaRegalo_DeserializaMontoConTarjetaRegalo()
        {
            const string pagoJson = """
                {
                  "pedidoId": 10,
                  "metodoPago": "MercadoPago",
                  "monto": 1500,
                  "subtotal": 1400,
                  "costoEnvio": 100,
                  "fecha": "2026-12-20T10:00:00",
                  "transaccionPagoId": "tx-1",
                  "montoConTarjetaRegalo": 500
                }
                """;
            const string reembolsoJson = """
                {
                  "pedidoId": 10,
                  "metodoPago": "MercadoPago",
                  "monto": 1500,
                  "fecha": "2026-12-20T11:00:00",
                  "motivo": "cancelacion",
                  "montoConTarjetaRegalo": 500
                }
                """;

            var pago = JsonSerializer.Deserialize<PagoAprobadoEvento>(pagoJson, Json)!;
            var reembolso = JsonSerializer.Deserialize<PagoReembolsadoEvento>(reembolsoJson, Json)!;

            Assert.Equal(500m, pago.MontoConTarjetaRegalo);
            Assert.Equal(500m, reembolso.MontoConTarjetaRegalo);
        }
    }
}
