using Tesoreria.Application.Contabilidad;
using Tesoreria.Domain.Entities;
using Tesoreria.Infrastructure.Services.Contabilidad;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Services
{
    /// <summary>
    /// Consultas del libro mayor: balance de sumas y saldos por cuenta con su
    /// saldo natural, listado con filtros y detalle de un asiento. Las sumas se
    /// resuelven en memoria después del fetch (regla del proyecto).
    /// </summary>
    public class AsientoQueryServiceTests
    {
        private static readonly DateTime Fecha = new(2026, 12, 10, 10, 0, 0);

        private static Asiento Cobro(Dictionary<string, int> cuentas, DateTime? fecha = null)
            => Asiento.Crear(
                "Cobro del pedido #10",
                OrigenAsiento.PagoAprobado,
                fecha ?? Fecha,
                new[]
                {
                    LineaAsiento.AlDebe(cuentas[CodigosCuenta.MercadoPagoACobrar], 1500m),
                    LineaAsiento.AlHaber(cuentas[CodigosCuenta.Ventas], 1400m),
                    LineaAsiento.AlHaber(cuentas[CodigosCuenta.Envios], 100m)
                },
                referenciaExterna: "tx-1",
                creadoPor: "sistema");

        private static Asiento ContraAsiento(Dictionary<string, int> cuentas, DateTime? fecha = null)
            => Asiento.Crear(
                "Reembolso del pedido #10",
                OrigenAsiento.PagoReembolsado,
                fecha ?? Fecha.AddHours(1),
                new[]
                {
                    LineaAsiento.AlDebe(cuentas[CodigosCuenta.Ventas], 1400m),
                    LineaAsiento.AlDebe(cuentas[CodigosCuenta.Envios], 100m),
                    LineaAsiento.AlHaber(cuentas[CodigosCuenta.MercadoPagoACobrar], 1500m)
                });

        private static async Task SembrarAsync(TestDatabase db, params Asiento[] asientos)
        {
            await using var context = db.CreateContext();
            context.Asientos.AddRange(asientos);
            await context.SaveChangesAsync();
        }

        [Fact]
        public async Task Balance_SinAsientos_ListaElPlanEnCero()
        {
            using var db = new TestDatabase();
            await using var context = db.CreateContext();

            var balance = await new AsientoQueryService(context).ObtenerBalanceAsync();

            Assert.Equal(10, balance.Cuentas.Count);
            Assert.All(balance.Cuentas, c => Assert.Equal(0m, c.Saldo));
            Assert.Equal(0m, balance.TotalDebe);
            Assert.Equal(0m, balance.TotalHaber);
        }

        [Fact]
        public async Task Balance_TrasUnCobro_MuestraElSaldoNaturalDeCadaCuenta()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
                await SembrarAsync(db, Cobro(TestDatabase.PlanDeCuentas(seed)));

            await using var context = db.CreateContext();
            var balance = await new AsientoQueryService(context).ObtenerBalanceAsync();

            Assert.Equal(1500m, Cuenta(balance, CodigosCuenta.MercadoPagoACobrar).Saldo);
            Assert.Equal(1400m, Cuenta(balance, CodigosCuenta.Ventas).Saldo);
            Assert.Equal(100m, Cuenta(balance, CodigosCuenta.Envios).Saldo);
            Assert.Equal(1500m, balance.TotalDebe);
            Assert.Equal(1500m, balance.TotalHaber);

            // Las cuentas sin movimientos quedan explícitas en el balance.
            Assert.Equal(0m, Cuenta(balance, CodigosCuenta.Caja).Saldo);
        }

        [Fact]
        public async Task Balance_TrasCobroYContraAsiento_LosSaldosVuelvenACero()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var cuentas = TestDatabase.PlanDeCuentas(seed);
                await SembrarAsync(db, Cobro(cuentas), ContraAsiento(cuentas));
            }

            await using var context = db.CreateContext();
            var balance = await new AsientoQueryService(context).ObtenerBalanceAsync();

            Assert.All(balance.Cuentas, c => Assert.Equal(0m, c.Saldo));
            Assert.Equal(3000m, balance.TotalDebe);
            Assert.Equal(3000m, balance.TotalHaber);
        }

        [Fact]
        public async Task ObtenerAsiento_Existente_DevuelveLineasConCuentaYTotales()
        {
            using var db = new TestDatabase();
            int asientoId;

            await using (var seed = db.CreateContext())
            {
                var asiento = Cobro(TestDatabase.PlanDeCuentas(seed));
                await SembrarAsync(db, asiento);
                asientoId = asiento.AsientoId;
            }

            await using var context = db.CreateContext();
            var detalle = await new AsientoQueryService(context).ObtenerAsientoAsync(asientoId);

            Assert.NotNull(detalle);
            Assert.Equal(asientoId, detalle.AsientoId);
            Assert.Equal("PagoAprobado", detalle.Origen);
            Assert.Equal("tx-1", detalle.ReferenciaExterna);
            Assert.Equal("sistema", detalle.CreadoPor);
            Assert.Equal(3, detalle.Lineas.Count);
            Assert.Equal(1500m, detalle.TotalDebe);
            Assert.Equal(1500m, detalle.TotalHaber);

            var envio = Assert.Single(detalle.Lineas, l => l.CuentaCodigo == CodigosCuenta.Envios);
            Assert.Equal("Envíos", envio.CuentaNombre);
            Assert.Equal(100m, envio.Haber);
        }

        [Fact]
        public async Task ObtenerAsiento_Inexistente_DevuelveNull()
        {
            using var db = new TestDatabase();
            await using var context = db.CreateContext();

            var detalle = await new AsientoQueryService(context).ObtenerAsientoAsync(999);

            Assert.Null(detalle);
        }

        [Fact]
        public async Task ObtenerAsientos_OrdenaDelMasNuevoAlMasViejo()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var cuentas = TestDatabase.PlanDeCuentas(seed);
                await SembrarAsync(db, Cobro(cuentas), ContraAsiento(cuentas));
            }

            await using var context = db.CreateContext();
            var asientos = await new AsientoQueryService(context).ObtenerAsientosAsync();

            Assert.Equal(2, asientos.Count);
            Assert.True(asientos[0].AsientoId > asientos[1].AsientoId);
            Assert.Equal("PagoReembolsado", asientos[0].Origen);
            Assert.Equal(1500m, asientos[0].Total);
            Assert.Equal(3, asientos[0].CantidadLineas);
        }

        [Fact]
        public async Task ObtenerAsientos_FiltraPorCuentaYPorFecha()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
            {
                var cuentas = TestDatabase.PlanDeCuentas(seed);
                await SembrarAsync(db, Cobro(cuentas), ContraAsiento(cuentas));

                await using var context = db.CreateContext();
                var servicio = new AsientoQueryService(context);

                var soloMercadoPago = await servicio.ObtenerAsientosAsync(
                    cuentaId: cuentas[CodigosCuenta.MercadoPagoACobrar]);
                Assert.Equal(2, soloMercadoPago.Count);

                var soloCaja = await servicio.ObtenerAsientosAsync(cuentaId: cuentas[CodigosCuenta.Caja]);
                Assert.Empty(soloCaja);

                var hastaElCobro = await servicio.ObtenerAsientosAsync(hasta: Fecha.AddMinutes(30));
                var desdeElReembolso = await servicio.ObtenerAsientosAsync(desde: Fecha.AddMinutes(30));

                Assert.Single(hastaElCobro);
                Assert.Equal("PagoAprobado", hastaElCobro[0].Origen);
                Assert.Single(desdeElReembolso);
                Assert.Equal("PagoReembolsado", desdeElReembolso[0].Origen);
            }
        }

        [Fact]
        public async Task ObtenerAsientos_HastaComoFechaSinHora_IncluyeElDiaCompleto()
        {
            using var db = new TestDatabase();
            await using (var seed = db.CreateContext())
                await SembrarAsync(db, Cobro(TestDatabase.PlanDeCuentas(seed)));

            await using var context = db.CreateContext();
            var servicio = new AsientoQueryService(context);

            var incluyeElDia = await servicio.ObtenerAsientosAsync(
                hasta: new DateTime(2026, 12, 10));
            Assert.Single(incluyeElDia);

            var diaAnterior = await servicio.ObtenerAsientosAsync(
                hasta: new DateTime(2026, 12, 9));
            Assert.Empty(diaAnterior);
        }

        private static SaldoCuentaDto Cuenta(BalanceDto balance, string codigo)
            => Assert.Single(balance.Cuentas, c => c.Codigo == codigo);
    }
}
