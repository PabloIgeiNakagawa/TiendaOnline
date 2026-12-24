using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Tesoreria.Application.Conciliacion;
using Tesoreria.Application.Eventos;
using Tesoreria.Domain.Entities;
using Tesoreria.Domain.Exceptions;
using Tesoreria.Infrastructure.Persistence;
using Tesoreria.Infrastructure.Services.Conciliacion;
using Tesoreria.Infrastructure.Services.Eventos;
using Tesoreria.Tests.TestSupport;

namespace Tesoreria.Tests.Services
{
    /// <summary>
    /// Importación idempotente de lotes, matching contra los pagos aprobados y
    /// arqueo contra el saldo de Caja. La conciliación es evidencia: no mueve
    /// el ledger, y un pago se usa una sola vez.
    /// </summary>
    public class ConciliacionServiceTests
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private static ConciliacionService Sut(TesoreriaContext context)
            => new(context, new CsvDeMovimientos(), NullLogger<ConciliacionService>.Instance);

        private static string CsvMercadoPago(params (string Fecha, string Referencia, string Monto)[] filas)
            => "DATE,SOURCE_ID,SETTLEMENT_NET_AMOUNT\n"
               + string.Join('\n', filas.Select(f => $"{f.Fecha},{f.Referencia},{f.Monto}"));

        private static string CsvBanco(params (string Fecha, string Referencia, string Monto)[] filas)
            => "FECHA;COMPROBANTE;IMPORTE\n"
               + string.Join('\n', filas.Select(f => $"{f.Fecha};{f.Referencia};{f.Monto}"));

        private static Task<ResultadoImportacionDto> ImportarAsync(
            ConciliacionService sut,
            string contenido,
            FormatoCsv formato = FormatoCsv.MercadoPago,
            string nombre = "extracto.csv")
            => sut.ImportarCsvAsync(new ImportarCsvRequest(nombre, contenido, formato));

        private static async Task<int> SembrarPagoAsync(
            TesoreriaContext context,
            int pedidoId,
            string metodo = "MercadoPago",
            decimal monto = 1000m,
            DateTime? fecha = null,
            string? transaccion = null,
            decimal conTarjeta = 0m)
        {
            var dia = fecha ?? new DateTime(2026, 12, 1, 10, 0, 0);
            var ingesta = new EventoIngestaService(context, NullLogger<EventoIngestaService>.Instance);

            var evento = new EventoEntranteDto(
                Guid.NewGuid(),
                TiposEventoTesoreria.PagoAprobado,
                dia,
                JsonSerializer.SerializeToElement(new
                {
                    pedidoId,
                    metodoPago = metodo,
                    monto,
                    subtotal = monto,
                    costoEnvio = 0m,
                    fecha = dia,
                    transaccionPagoId = transaccion,
                    montoConTarjetaRegalo = conTarjeta
                }, Json));

            var resultado = await ingesta.ProcesarAsync(evento);
            Assert.Equal(ResultadoIngesta.Aplicado, resultado.Resultado);

            return (await context.PagosRegistrados.AsNoTracking()
                .SingleAsync(p => p.PedidoId == pedidoId)).PagoRegistradoId;
        }

        private static void SembrarCaja(TesoreriaContext context, decimal monto, DateTime fecha)
        {
            var plan = TestDatabase.PlanDeCuentas(context);

            var asiento = Asiento.Crear(
                "Aporte de caja",
                OrigenAsiento.Ajuste,
                fecha,
                new List<LineaAsiento>
                {
                    LineaAsiento.AlDebe(plan[CodigosCuenta.Caja], monto),
                    LineaAsiento.AlHaber(plan[CodigosCuenta.Ventas], monto)
                });

            context.Asientos.Add(asiento);
            context.SaveChanges();
        }

        [Fact]
        public async Task Importar_CsvValido_PersisteElLoteYLosMovimientosPendientes()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var resultado = await ImportarAsync(Sut(ctx), CsvMercadoPago(
                ("2026-12-01", "MP-1", "1000.00"),
                ("2026-12-02", "MP-2", "1500.50")));

            Assert.True(resultado.Importado);
            Assert.False(resultado.ArchivoDuplicado);
            Assert.NotNull(resultado.ImportacionId);
            Assert.Equal(2, resultado.FilasLeidas);
            Assert.Equal(2, resultado.FilasImportadas);
            Assert.Equal(0, resultado.FilasDuplicadas);
            Assert.Empty(resultado.Errores);

            var importacion = await ctx.ImportacionesConciliacion.AsNoTracking().SingleAsync();
            Assert.Equal(FormatoImportacion.LiquidacionMercadoPago, importacion.Formato);
            Assert.Equal(64, importacion.HashArchivo.Length);
            Assert.Equal(2, importacion.FilasImportadas);

            var movimientos = await ctx.MovimientosExternos.AsNoTracking()
                .OrderBy(m => m.MovimientoExternoId)
                .ToListAsync();

            Assert.Equal(2, movimientos.Count);
            Assert.All(movimientos, m =>
            {
                Assert.Equal(OrigenMovimientoExterno.LiquidacionMercadoPago, m.Origen);
                Assert.Equal(EstadoMovimientoExterno.Pendiente, m.Estado);
                Assert.Equal(importacion.ImportacionConciliacionId, m.ImportacionConciliacionId);
                Assert.Null(m.PagoRegistradoId);
            });
        }

        [Fact]
        public async Task Importar_MismoArchivoDosVeces_EsDuplicadoYNoDuplicaMovimientos()
        {
            using var db = new TestDatabase();
            var contenido = CsvMercadoPago(("2026-12-01", "MP-1", "1000.00"));

            int primeraImportacionId;

            await using (var ctx = db.CreateContext())
            {
                primeraImportacionId = (await ImportarAsync(Sut(ctx), contenido)).ImportacionId!.Value;
            }

            await using (var ctx = db.CreateContext())
            {
                var segunda = await ImportarAsync(Sut(ctx), contenido, nombre: "otro-nombre.csv");

                Assert.False(segunda.Importado);
                Assert.True(segunda.ArchivoDuplicado);
                Assert.Equal(primeraImportacionId, segunda.ImportacionId);
                Assert.Equal(0, segunda.FilasImportadas);
            }

            await using var verify = db.CreateContext();
            Assert.Equal(1, await verify.ImportacionesConciliacion.CountAsync());
            Assert.Equal(1, await verify.MovimientosExternos.CountAsync());
        }

        [Fact]
        public async Task Importar_ReferenciaYaImportada_LaSalteaYCuentaDuplicadas()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await ImportarAsync(Sut(ctx), CsvMercadoPago(
                ("2026-12-01", "MP-1", "1000.00"),
                ("2026-12-02", "MP-2", "2000.00")));

            var segunda = await ImportarAsync(Sut(ctx), CsvMercadoPago(
                ("2026-12-02", "MP-2", "2000.00"),
                ("2026-12-03", "MP-3", "3000.00")));

            Assert.True(segunda.Importado);
            Assert.Equal(2, segunda.FilasLeidas);
            Assert.Equal(1, segunda.FilasImportadas);
            Assert.Equal(1, segunda.FilasDuplicadas);
            Assert.Equal(3, await ctx.MovimientosExternos.CountAsync());
        }

        [Fact]
        public async Task Importar_ReferenciaRepetidaDentroDelArchivo_ImportaUnaSola()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var resultado = await ImportarAsync(Sut(ctx), CsvMercadoPago(
                ("2026-12-01", "MP-1", "1000.00"),
                ("2026-12-01", "MP-1", "1000.00")));

            Assert.True(resultado.Importado);
            Assert.Equal(2, resultado.FilasLeidas);
            Assert.Equal(1, resultado.FilasImportadas);
            Assert.Equal(1, resultado.FilasDuplicadas);
        }

        [Fact]
        public async Task Importar_CsvInvalido_NoGrabaNadaYDevuelveLosErrores()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var resultado = await ImportarAsync(Sut(ctx), CsvMercadoPago(
                ("2026-12-01", "MP-1", "abc")));

            Assert.False(resultado.Importado);
            Assert.False(resultado.ArchivoDuplicado);
            Assert.Null(resultado.ImportacionId);
            Assert.Single(resultado.Errores);
            Assert.Equal(2, resultado.Errores[0].Linea);
            Assert.Equal(0, await ctx.ImportacionesConciliacion.CountAsync());
            Assert.Equal(0, await ctx.MovimientosExternos.CountAsync());
        }

        [Fact]
        public async Task Conciliar_MatchPorReferencia_ConciliaSinDiferencia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var pagoId = await SembrarPagoAsync(ctx, pedidoId: 10, monto: 1500m, transaccion: "MP-1");
            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-01", "MP-1", "1500.00")));

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Conciliados);
            Assert.Equal(0, resultado.SinMatch);

            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimiento.Estado);
            Assert.Equal(pagoId, movimiento.PagoRegistradoId);
            Assert.Equal(1500m, movimiento.MontoEsperado);
            Assert.Equal(0m, movimiento.Diferencia);
            Assert.Null(movimiento.CuentaSugerida);
        }

        [Fact]
        public async Task Conciliar_PagoConTarjetaRegalo_MatcheaContraElNetoCobrado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var pagoId = await SembrarPagoAsync(
                ctx, pedidoId: 21, monto: 1500m, transaccion: "MP-G1", conTarjeta: 500m);
            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-01", "MP-G1", "1000.00")));

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Conciliados);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimiento.Estado);
            Assert.Equal(pagoId, movimiento.PagoRegistradoId);
            Assert.Equal(1000m, movimiento.MontoEsperado);
            Assert.Equal(0m, movimiento.Diferencia);
            Assert.Null(movimiento.CuentaSugerida);
        }

        [Fact]
        public async Task Conciliar_PagoConTarjetaRegaloSinReferencia_MatcheaElNetoPorImporteYVentana()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 22, metodo: "Transferencia", monto: 2000m,
                fecha: new DateTime(2026, 12, 5, 10, 0, 0), conTarjeta: 600m);

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("05/12/2026", "", "1.400,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Conciliados);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimiento.Estado);
            Assert.Equal(1400m, movimiento.MontoEsperado);
            Assert.Equal(0m, movimiento.Diferencia);
        }

        [Fact]
        public async Task Conciliar_PagoConTarjetaRegaloConTotalInformado_QuedaConDiferencia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 23, monto: 1500m, transaccion: "MP-G3", conTarjeta: 500m);
            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-01", "MP-G3", "1500.00")));

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.ConDiferencia);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.ConDiferencia, movimiento.Estado);
            Assert.Equal(1000m, movimiento.MontoEsperado);
            Assert.Equal(500m, movimiento.Diferencia);
            Assert.Equal(CodigosCuenta.DiferenciasDeConciliacion, movimiento.CuentaSugerida);
        }

        [Fact]
        public async Task Conciliar_SinReferenciaMismoMontoYDentroDeLaVentana_Concilia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 11, metodo: "Transferencia", monto: 2000m,
                fecha: new DateTime(2026, 12, 8, 10, 0, 0));

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("05/12/2026", "", "2.000,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Conciliados);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimiento.Estado);
            Assert.NotNull(movimiento.PagoRegistradoId);
        }

        [Fact]
        public async Task Conciliar_MismoMontoFueraDeLaVentana_NoMatchea()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 12, metodo: "Transferencia", monto: 2000m,
                fecha: new DateTime(2026, 12, 1, 10, 0, 0));

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("20/12/2026", "", "2.000,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.SinMatch);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Pendiente, movimiento.Estado);
            Assert.Null(movimiento.PagoRegistradoId);
        }

        [Fact]
        public async Task Conciliar_MovimientoBancarioNoUsaPagosDeMercadoPago()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 13, metodo: "MercadoPago", monto: 2000m,
                fecha: new DateTime(2026, 12, 5, 10, 0, 0));

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("05/12/2026", "", "2.000,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.SinMatch);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Pendiente, movimiento.Estado);
        }

        [Fact]
        public async Task Conciliar_MasDeUnCandidato_QuedaAmbiguoSinPago()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(ctx, pedidoId: 14, metodo: "Transferencia", monto: 1000m,
                fecha: new DateTime(2026, 12, 1, 10, 0, 0));
            await SembrarPagoAsync(ctx, pedidoId: 15, metodo: "Transferencia", monto: 1000m,
                fecha: new DateTime(2026, 12, 2, 10, 0, 0));

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("03/12/2026", "", "1.000,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Ambiguos);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.Ambiguo, movimiento.Estado);
            Assert.Null(movimiento.PagoRegistradoId);
            Assert.Null(movimiento.MontoEsperado);
        }

        [Fact]
        public async Task Conciliar_PagoYaUsado_NoSeReutiliza()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(ctx, pedidoId: 16, metodo: "Transferencia", monto: 1000m,
                fecha: new DateTime(2026, 12, 1, 10, 0, 0));

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(
                    ("02/12/2026", "", "1.000,00"),
                    ("03/12/2026", "", "1.000,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.Conciliados);
            Assert.Equal(1, resultado.SinMatch);

            var movimientos = await ctx.MovimientosExternos.AsNoTracking()
                .OrderBy(m => m.MovimientoExternoId)
                .ToListAsync();

            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimientos[0].Estado);
            Assert.Equal(EstadoMovimientoExterno.Pendiente, movimientos[1].Estado);
        }

        [Fact]
        public async Task Conciliar_ReferenciaConNetoMenor_SugiereComisionDeMercadoPago()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(ctx, pedidoId: 17, monto: 1000m, transaccion: "MP-9");
            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-01", "MP-9", "950.00")));

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.ConDiferencia);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(EstadoMovimientoExterno.ConDiferencia, movimiento.Estado);
            Assert.Equal(-50m, movimiento.Diferencia);
            Assert.Equal(CodigosCuenta.ComisionesMercadoPago, movimiento.CuentaSugerida);
        }

        [Fact]
        public async Task Conciliar_ReferenciaBancariaConMenosPlata_SugiereDiferencias()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(
                ctx, pedidoId: 18, metodo: "Transferencia", monto: 1000m,
                fecha: new DateTime(2026, 12, 1, 10, 0, 0), transaccion: "TRF-9");

            await ImportarAsync(
                Sut(ctx),
                CsvBanco(("01/12/2026", "TRF-9", "900,00")),
                FormatoCsv.Banco);

            var resultado = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, resultado.ConDiferencia);
            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(-100m, movimiento.Diferencia);
            Assert.Equal(CodigosCuenta.DiferenciasDeConciliacion, movimiento.CuentaSugerida);
        }

        [Fact]
        public async Task Conciliar_AmbiguoQueQuedaConUnSoloCandidato_SeConcilia()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await SembrarPagoAsync(ctx, pedidoId: 19, monto: 1000m,
                fecha: new DateTime(2026, 12, 1, 10, 0, 0), transaccion: "MP-A");
            await SembrarPagoAsync(ctx, pedidoId: 20, monto: 1000m,
                fecha: new DateTime(2026, 12, 1, 11, 0, 0), transaccion: "MP-B");

            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-02", "MP-OTRA", "1000.00")));

            var primera = await Sut(ctx).ConciliarPendientesAsync();
            Assert.Equal(1, primera.Ambiguos);

            // El pago de la referencia fuerte se usa primero; en la pasada
            // siguiente queda un solo candidato para el ambiguo.
            await ImportarAsync(Sut(ctx), CsvMercadoPago(("2026-12-03", "MP-A", "1000.00")));
            var segunda = await Sut(ctx).ConciliarPendientesAsync();

            Assert.Equal(1, segunda.Conciliados);
            Assert.Equal(1, segunda.Ambiguos);

            var tercera = await Sut(ctx).ConciliarPendientesAsync();
            Assert.Equal(1, tercera.Conciliados);

            var movimientos = await ctx.MovimientosExternos.AsNoTracking()
                .OrderBy(m => m.MovimientoExternoId)
                .ToListAsync();

            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimientos[0].Estado);
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimientos[1].Estado);
            Assert.NotNull(movimientos[0].PagoRegistradoId);
            Assert.NotEqual(movimientos[0].PagoRegistradoId, movimientos[1].PagoRegistradoId);
        }

        [Fact]
        public async Task RegistrarArqueo_SaldoDeCajaCoincide_QuedaConciliadoSinPago()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            SembrarCaja(ctx, 1000m, new DateTime(2026, 12, 1, 9, 0, 0));

            var resultado = await Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(
                new DateTime(2026, 12, 1, 18, 0, 0), 1000m, "Cierre del día"));

            Assert.True(resultado.Conciliado);
            Assert.Equal(1000m, resultado.SaldoEsperado);
            Assert.Equal(0m, resultado.Diferencia);
            Assert.Null(resultado.CuentaSugerida);

            var movimiento = await ctx.MovimientosExternos.AsNoTracking().SingleAsync();
            Assert.Equal(OrigenMovimientoExterno.ArqueoCaja, movimiento.Origen);
            Assert.Equal(EstadoMovimientoExterno.Conciliado, movimiento.Estado);
            Assert.Null(movimiento.PagoRegistradoId);
            Assert.Equal("Cierre del día", movimiento.Descripcion);
        }

        [Fact]
        public async Task RegistrarArqueo_SaldoNoCoincide_QuedaConDiferenciaYSugiereCuenta()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            SembrarCaja(ctx, 1000m, new DateTime(2026, 12, 1, 9, 0, 0));

            var resultado = await Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(
                new DateTime(2026, 12, 1), 900m, null));

            Assert.False(resultado.Conciliado);
            Assert.Equal(-100m, resultado.Diferencia);
            Assert.Equal(CodigosCuenta.DiferenciasDeConciliacion, resultado.CuentaSugerida);
        }

        [Fact]
        public async Task RegistrarArqueo_NoTomaAsientosPosterioresALaFecha()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            SembrarCaja(ctx, 1000m, new DateTime(2026, 12, 1, 9, 0, 0));
            SembrarCaja(ctx, 500m, new DateTime(2026, 12, 5, 9, 0, 0));

            var resultado = await Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(
                new DateTime(2026, 12, 1), 1000m, null));

            Assert.Equal(1000m, resultado.SaldoEsperado);
            Assert.True(resultado.Conciliado);
        }

        [Fact]
        public async Task RegistrarArqueo_FechaDefault_LanzaConciliacionInvalida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await Assert.ThrowsAsync<ConciliacionInvalidaException>(() =>
                Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(default, 100m, null)));
        }

        [Fact]
        public async Task RegistrarArqueo_MontoNegativo_LanzaConciliacionInvalida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await Assert.ThrowsAsync<ConciliacionInvalidaException>(() =>
                Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(
                    new DateTime(2026, 12, 1), -1m, null)));
        }

        [Fact]
        public async Task RegistrarArqueo_ObservacionMuyLarga_LanzaConciliacionInvalida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            await Assert.ThrowsAsync<ConciliacionInvalidaException>(() =>
                Sut(ctx).RegistrarArqueoAsync(new RegistrarArqueoRequest(
                    new DateTime(2026, 12, 1), 100m, new string('x', 201))));
        }

        [Fact]
        public async Task ObtenerResumen_CuentaEstadosYTotalesDeDiferencias()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();

            var importacion = new ImportacionConciliacion
            {
                HashArchivo = new string('a', 64),
                Formato = FormatoImportacion.LiquidacionMercadoPago,
                NombreArchivo = "mp.csv",
                ImportadoEn = new DateTime(2026, 12, 2, 10, 0, 0),
                FilasLeidas = 4,
                FilasImportadas = 3,
                FilasDuplicadas = 1
            };

            ctx.ImportacionesConciliacion.Add(importacion);
            ctx.MovimientosExternos.AddRange(
                new MovimientoExterno
                {
                    Importacion = importacion,
                    Origen = OrigenMovimientoExterno.LiquidacionMercadoPago,
                    Fecha = new DateTime(2026, 12, 1),
                    Monto = 100m,
                    Estado = EstadoMovimientoExterno.Conciliado,
                    MontoEsperado = 100m,
                    Diferencia = 0m
                },
                new MovimientoExterno
                {
                    Importacion = importacion,
                    Origen = OrigenMovimientoExterno.LiquidacionMercadoPago,
                    Fecha = new DateTime(2026, 12, 1),
                    Monto = 90m,
                    Estado = EstadoMovimientoExterno.ConDiferencia,
                    MontoEsperado = 100m,
                    Diferencia = -10m,
                    CuentaSugerida = CodigosCuenta.ComisionesMercadoPago
                },
                new MovimientoExterno
                {
                    Importacion = importacion,
                    Origen = OrigenMovimientoExterno.LiquidacionMercadoPago,
                    Fecha = new DateTime(2026, 12, 1),
                    Monto = 50m,
                    Estado = EstadoMovimientoExterno.Pendiente
                },
                new MovimientoExterno
                {
                    Origen = OrigenMovimientoExterno.ExtractoBancario,
                    Fecha = new DateTime(2026, 12, 1),
                    Monto = 70m,
                    Estado = EstadoMovimientoExterno.Ambiguo
                });
            await ctx.SaveChangesAsync();

            var resumen = await Sut(ctx).ObtenerResumenAsync();

            Assert.Equal(1, resumen.Pendientes);
            Assert.Equal(1, resumen.Conciliados);
            Assert.Equal(1, resumen.ConDiferencia);
            Assert.Equal(1, resumen.Ambiguos);
            Assert.Equal(-10m, resumen.TotalDiferencias);
            Assert.Single(resumen.Importaciones);
            Assert.Equal("LiquidacionMercadoPago", resumen.Importaciones[0].Formato);
            Assert.Equal(4, resumen.Movimientos.Count);

            // El listado viene del más nuevo al más viejo; el orden exacto entre
            // filas del mismo lote depende de la inserción, se busca por valor.
            Assert.Contains(resumen.Movimientos,
                m => m.Origen == "ExtractoBancario" && m.Estado == "Ambiguo");
        }
    }
}
