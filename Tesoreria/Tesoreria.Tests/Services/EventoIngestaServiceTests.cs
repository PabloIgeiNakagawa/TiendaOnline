using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Tesoreria.Application.Eventos;
using Tesoreria.Domain.Entities;
using Tesoreria.Infrastructure.Persistence;
using Tesoreria.Infrastructure.Services.Eventos;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Services
{
    /// <summary>
    /// Ingesta de eventos de la tienda: cada evento se confirma junto con su
    /// asiento (o no se confirma nada) y la idempotencia tiene dos capas: el
    /// EventoId del outbox y el estado económico del pedido. Los tests corren
    /// sobre el esquema real con SQLite in-memory.
    /// </summary>
    public class EventoIngestaServiceTests
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly DateTime Ocurrido = new(2026, 12, 10, 15, 30, 0);

        private static EventoIngestaService Sut(TesoreriaContext context)
            => new(context, NullLogger<EventoIngestaService>.Instance);

        private static EventoEntranteDto Evento(string tipo, object payload, Guid? eventoId = null)
            => new(eventoId ?? Guid.NewGuid(), tipo, Ocurrido, JsonSerializer.SerializeToElement(payload, Json));

        private static object PagoAprobado(
            int pedidoId = 10,
            string metodo = "MercadoPago",
            decimal monto = 1500m,
            decimal subtotal = 1400m,
            decimal costoEnvio = 100m)
            => new
            {
                pedidoId,
                metodoPago = metodo,
                monto,
                subtotal,
                costoEnvio,
                fecha = Ocurrido,
                transaccionPagoId = "tx-1"
            };

        private static object PagoReembolsado(
            int pedidoId = 10,
            string metodo = "MercadoPago",
            decimal monto = 1500m,
            string motivo = "cancelacion")
            => new { pedidoId, metodoPago = metodo, monto, fecha = Ocurrido, motivo };

        [Fact]
        public async Task Procesar_PagoAprobado_ContabilizaYProyectaElPago()
        {
            using var db = new TestDatabase();
            var eventoId = Guid.NewGuid();

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado(), eventoId));

                Assert.Equal(ResultadoIngesta.Aplicado, resultado.Resultado);
            }

            await using var verify = db.CreateContext();

            var asiento = await verify.Asientos
                .Include(a => a.Lineas)
                    .ThenInclude(l => l.Cuenta)
                .SingleAsync();
            Assert.Equal(OrigenAsiento.PagoAprobado, asiento.Origen);
            Assert.Equal(eventoId, asiento.EventoId);
            Assert.Equal("tx-1", asiento.ReferenciaExterna);
            Assert.Equal(3, asiento.Lineas.Count);
            Assert.Equal(1500m, asiento.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.MercadoPagoACobrar).Debe);
            Assert.Equal(1400m, asiento.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.Ventas).Haber);
            Assert.Equal(100m, asiento.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.Envios).Haber);

            var pago = await verify.PagosRegistrados.SingleAsync();
            Assert.Equal(10, pago.PedidoId);
            Assert.Equal("MercadoPago", pago.MetodoPago);
            Assert.Equal(1500m, pago.Monto);
            Assert.Equal(EstadoPagoRegistrado.Aprobado, pago.Estado);
            Assert.Equal(asiento.AsientoId, pago.AsientoId);
            Assert.Null(pago.AsientoReembolsoId);

            var recibo = await verify.EventosProcesados.SingleAsync();
            Assert.Equal(eventoId, recibo.EventoId);
            Assert.Equal(TiposEventoTesoreria.PagoAprobado, recibo.Tipo);
            Assert.Contains("\"pedidoId\":10", recibo.Payload);
        }

        [Fact]
        public async Task Procesar_MismoEventoDosVeces_ElSegundoEsDuplicadoYSoloHayUnAsiento()
        {
            using var db = new TestDatabase();
            var evento = Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado());

            await using (var ctx = db.CreateContext())
            {
                Assert.Equal(ResultadoIngesta.Aplicado, (await Sut(ctx).ProcesarAsync(evento)).Resultado);
            }

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(evento);

                Assert.Equal(ResultadoIngesta.Duplicado, resultado.Resultado);
                Assert.Contains("ya fue procesado", resultado.Detalle);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(1, await verify.Asientos.CountAsync());
            Assert.Equal(1, await verify.PagosRegistrados.CountAsync());
            Assert.Equal(1, await verify.EventosProcesados.CountAsync());
        }

        [Fact]
        public async Task Procesar_MismoPedidoConOtroEvento_EsDuplicadoYNoCobraDosVeces()
        {
            using var db = new TestDatabase();

            await using (var ctx = db.CreateContext())
            {
                var primero = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado()));
                Assert.Equal(ResultadoIngesta.Aplicado, primero.Resultado);
            }

            await using (var ctx = db.CreateContext())
            {
                var segundo = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado()));

                Assert.Equal(ResultadoIngesta.Duplicado, segundo.Resultado);
                Assert.Contains("ya tiene un pago registrado", segundo.Detalle);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(1, await verify.Asientos.CountAsync());
            Assert.Equal(1, await verify.PagosRegistrados.CountAsync());
        }

        [Fact]
        public async Task Procesar_ReembolsoSobrePago_GeneraContraAsientoYActualizaLaProyeccion()
        {
            using var db = new TestDatabase();
            var idReembolso = Guid.NewGuid();

            await using (var ctx = db.CreateContext())
            {
                await Sut(ctx).ProcesarAsync(Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado()));

                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado(), idReembolso));

                Assert.Equal(ResultadoIngesta.Aplicado, resultado.Resultado);
            }

            await using var verify = db.CreateContext();

            var asientos = await verify.Asientos
                .Include(a => a.Lineas)
                    .ThenInclude(l => l.Cuenta)
                .OrderBy(a => a.AsientoId)
                .ToListAsync();

            Assert.Equal(2, asientos.Count);
            var contra = asientos[1];
            Assert.Equal(OrigenAsiento.PagoReembolsado, contra.Origen);
            Assert.Equal(idReembolso, contra.EventoId);
            Assert.Equal(1400m, contra.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.Ventas).Debe);
            Assert.Equal(100m, contra.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.Envios).Debe);
            Assert.Equal(1500m, contra.Lineas.Single(l => l.Cuenta.Codigo == CodigosCuenta.MercadoPagoACobrar).Haber);

            var pago = await verify.PagosRegistrados.SingleAsync();
            Assert.Equal(EstadoPagoRegistrado.Reembolsado, pago.Estado);
            Assert.Equal(contra.AsientoId, pago.AsientoReembolsoId);
            Assert.Equal(2, await verify.EventosProcesados.CountAsync());
        }

        [Fact]
        public async Task Procesar_ReembolsoSinPagoRegistrado_RechazaSinTocarElLedger()
        {
            using var db = new TestDatabase();

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado()));

                Assert.Equal(ResultadoIngesta.Invalido, resultado.Resultado);
                Assert.Contains("No hay un pago registrado", resultado.Detalle);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(0, await verify.Asientos.CountAsync());
            Assert.Equal(0, await verify.PagosRegistrados.CountAsync());
            Assert.Equal(0, await verify.EventosProcesados.CountAsync());
        }

        [Fact]
        public async Task Procesar_ReembolsoDoble_ElSegundoEsDuplicadoYNoGeneraOtroAsiento()
        {
            using var db = new TestDatabase();

            await using (var ctx = db.CreateContext())
            {
                await Sut(ctx).ProcesarAsync(Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado()));
                await Sut(ctx).ProcesarAsync(Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado()));
            }

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado()));

                Assert.Equal(ResultadoIngesta.Duplicado, resultado.Resultado);
                Assert.Contains("ya fue reembolsado", resultado.Detalle);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(2, await verify.Asientos.CountAsync());
            Assert.Equal(EstadoPagoRegistrado.Reembolsado,
                (await verify.PagosRegistrados.SingleAsync()).Estado);
        }

        [Fact]
        public async Task Procesar_ReembolsoAntesDelPago_SeRechazaYElReintentoAplica()
        {
            using var db = new TestDatabase();
            var idReembolso = Guid.NewGuid();

            await using (var ctx = db.CreateContext())
            {
                var temprano = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado(), idReembolso));
                Assert.Equal(ResultadoIngesta.Invalido, temprano.Resultado);

                // El publicador lo reintenta: cuando el pago ya está, aplica.
                await Sut(ctx).ProcesarAsync(Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado()));
                var reintento = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoReembolsado, PagoReembolsado(), idReembolso));
                Assert.Equal(ResultadoIngesta.Aplicado, reintento.Resultado);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(2, await verify.Asientos.CountAsync());
        }

        [Fact]
        public async Task Procesar_TipoDesconocido_NoRegistraNada()
        {
            using var db = new TestDatabase();

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento("pago.estornado", PagoAprobado()));

                Assert.Equal(ResultadoIngesta.TipoDesconocido, resultado.Resultado);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(0, await verify.EventosProcesados.CountAsync());
            Assert.Equal(0, await verify.Asientos.CountAsync());
        }

        [Fact]
        public async Task Procesar_PayloadQueNoCierra_RechazaSinRegistrarRecibo()
        {
            using var db = new TestDatabase();

            await using (var ctx = db.CreateContext())
            {
                var resultado = await Sut(ctx).ProcesarAsync(
                    Evento(TiposEventoTesoreria.PagoAprobado, PagoAprobado(monto: 1400m, costoEnvio: 100m)));

                Assert.Equal(ResultadoIngesta.Invalido, resultado.Resultado);
                Assert.Contains("no coincide", resultado.Detalle);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(0, await verify.Asientos.CountAsync());
            Assert.Equal(0, await verify.EventosProcesados.CountAsync());
        }

        [Fact]
        public async Task Procesar_SinEventoId_Rechaza()
        {
            using var db = new TestDatabase();

            await using var ctx = db.CreateContext();
            var evento = new EventoEntranteDto(
                Guid.Empty,
                TiposEventoTesoreria.PagoAprobado,
                Ocurrido,
                JsonSerializer.SerializeToElement(PagoAprobado(), Json));

            var resultado = await Sut(ctx).ProcesarAsync(evento);

            Assert.Equal(ResultadoIngesta.Invalido, resultado.Resultado);
            Assert.Contains("EventoId", resultado.Detalle);
        }

        [Fact]
        public async Task Procesar_PayloadQueNoEsObjeto_Rechaza()
        {
            using var db = new TestDatabase();

            await using var ctx = db.CreateContext();
            var evento = new EventoEntranteDto(
                Guid.NewGuid(),
                TiposEventoTesoreria.PagoAprobado,
                Ocurrido,
                JsonSerializer.SerializeToElement(new[] { 1, 2 }, Json));

            var resultado = await Sut(ctx).ProcesarAsync(evento);

            Assert.Equal(ResultadoIngesta.Invalido, resultado.Resultado);
            Assert.Contains("objeto JSON", resultado.Detalle);
        }

        [Fact]
        public async Task Procesar_PayloadConFormaEquivocada_RechazaSinRomper()
        {
            using var db = new TestDatabase();

            await using var ctx = db.CreateContext();
            var evento = new EventoEntranteDto(
                Guid.NewGuid(),
                TiposEventoTesoreria.PagoAprobado,
                Ocurrido,
                JsonSerializer.SerializeToElement(new { pedidoId = "no-es-un-id" }, Json));

            var resultado = await Sut(ctx).ProcesarAsync(evento);

            Assert.Equal(ResultadoIngesta.Invalido, resultado.Resultado);
            Assert.Contains("formato esperado", resultado.Detalle);
        }
    }
}
