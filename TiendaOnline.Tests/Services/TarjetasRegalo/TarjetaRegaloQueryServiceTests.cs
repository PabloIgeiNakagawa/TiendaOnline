using Microsoft.EntityFrameworkCore;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.TarjetasRegalo
{
    /// <summary>
    /// Consultas de tarjetas de regalo: validación del checkout (sin revelar el
    /// motivo del fallo), ownership de "mis tarjetas" y filtros del panel admin.
    /// </summary>
    public class TarjetaRegaloQueryServiceTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("no-es-un-codigo")]
        [InlineData("TS-ABCD-EFGH-JKL0")]
        public async Task ValidarParaCheckout_CodigoInvalido_NoValida(string? codigo)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ValidarParaCheckoutAsync(codigo, 1000m);

            Assert.False(resultado.Valida);
            Assert.Equal(0m, resultado.Saldo);
            Assert.Equal(0m, resultado.MontoAplicable);
            Assert.NotEmpty(resultado.Mensaje);
        }

        [Fact]
        public async Task ValidarParaCheckout_Inexistente_NoValida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ValidarParaCheckoutAsync("TS-AAAA-BBBB-CCCC", 1000m);

            Assert.False(resultado.Valida);
            Assert.Equal(0m, resultado.Saldo);
            Assert.NotEmpty(resultado.Mensaje);
        }

        [Theory]
        [InlineData(EstadoTarjetaRegalo.Agotada, 0)]
        [InlineData(EstadoTarjetaRegalo.Anulada, 50000)]
        [InlineData(EstadoTarjetaRegalo.Vencida, 50000)]
        public async Task ValidarParaCheckout_NoVigente_NoValida(EstadoTarjetaRegalo estado, decimal saldo)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: saldo, estado: estado);
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ValidarParaCheckoutAsync(tarjeta.Codigo, 1000m);

            Assert.False(resultado.Valida);
            Assert.Equal(0m, resultado.Saldo);
            Assert.Equal(0m, resultado.MontoAplicable);
            Assert.NotEmpty(resultado.Mensaje);
        }

        [Fact]
        public async Task ValidarParaCheckout_ActivaConVencimientoPasado_NoValida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            // Aunque el job diario todavía no la haya marcado Vencida, el reloj manda.
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m,
                fechaVencimiento: DateTime.Now.AddMinutes(-1));
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ValidarParaCheckoutAsync(tarjeta.Codigo, 1000m);

            Assert.False(resultado.Valida);
        }

        [Fact]
        public async Task ValidarParaCheckout_Activa_AplicableEsMinimoEntreSaldoYTotal()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 20000m);
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var contraTotalMayor = await sut.ValidarParaCheckoutAsync(tarjeta.Codigo, 30000m);
            Assert.True(contraTotalMayor.Valida);
            Assert.Equal(20000m, contraTotalMayor.Saldo);
            Assert.Equal(20000m, contraTotalMayor.MontoAplicable);
            Assert.Empty(contraTotalMayor.Mensaje);

            var contraTotalMenor = await sut.ValidarParaCheckoutAsync(tarjeta.Codigo, 7500.50m);
            Assert.True(contraTotalMenor.Valida);
            Assert.Equal(7500.50m, contraTotalMenor.MontoAplicable);

            var totalCero = await sut.ValidarParaCheckoutAsync(tarjeta.Codigo, 0m);
            Assert.True(totalCero.Valida);
            Assert.Equal(0m, totalCero.MontoAplicable);
        }

        [Fact]
        public async Task ValidarParaCheckout_AceptaCodigoEnMinusculasYSinGuiones()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, codigo: "TS-ABCD-EFGH-JKLM");
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ValidarParaCheckoutAsync("abcd efgh jklm", 10000m);

            Assert.True(resultado.Valida);
            Assert.Equal(10000m, resultado.MontoAplicable);
        }

        [Fact]
        public async Task ObtenerDelUsuario_DevuelveCompradasYDeDestinatarioYExcluyeAjenas()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var yo = TestDatabase.SeedUsuario(ctx, email: "yo@test.local");
            var otro = TestDatabase.SeedUsuario(ctx, email: "otro@test.local");
            var comprada = TestDatabase.SeedTarjetaRegalo(ctx, comprador: yo, destinatarioEmail: "regalo@test.local",
                fechaEmision: DateTime.Now.AddDays(-2));
            var recibida = TestDatabase.SeedTarjetaRegalo(ctx, comprador: otro, destinatarioEmail: "yo@test.local",
                fechaEmision: DateTime.Now.AddDays(-1));
            TestDatabase.SeedTarjetaRegalo(ctx, comprador: otro, destinatarioEmail: "otro@test.local",
                fechaEmision: DateTime.Now);
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var tarjetas = await sut.ObtenerDelUsuarioAsync(yo.UsuarioId, "yo@test.local");

            Assert.Equal(new[] { recibida.TarjetaRegaloId, comprada.TarjetaRegaloId },
                tarjetas.Select(t => t.TarjetaRegaloId));
            Assert.All(tarjetas, t => Assert.Equal("TS-****-****-" + t.Codigo[^4..], t.CodigoEnmascarado));
        }

        [Fact]
        public async Task ObtenerPorId_MapeaTarjetaCompletaODevuelveNull()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 25000m, saldo: 10000m,
                destinatarioNombre: "Ana", destinatarioEmail: "ana@test.local", mensaje: "Hola");
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var dto = await sut.ObtenerPorIdAsync(tarjeta.TarjetaRegaloId);
            var inexistente = await sut.ObtenerPorIdAsync(9999);

            Assert.NotNull(dto);
            Assert.Equal(tarjeta.Codigo, dto!.Codigo);
            Assert.Equal(25000m, dto.MontoInicial);
            Assert.Equal(10000m, dto.Saldo);
            Assert.Equal("Ana", dto.DestinatarioNombre);
            Assert.Equal("ana@test.local", dto.DestinatarioEmail);
            Assert.Equal("Hola", dto.Mensaje);
            Assert.Null(inexistente);
        }

        [Fact]
        public async Task ObtenerParaAdmin_FiltraPorEstadoEmailYCodigo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, destinatarioEmail: "ana@test.local");
            var anulada = TestDatabase.SeedTarjetaRegalo(ctx, estado: EstadoTarjetaRegalo.Anulada,
                destinatarioEmail: "luis@test.local");
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var porEstado = await sut.ObtenerParaAdminAsync(estado: EstadoTarjetaRegalo.Anulada);
            Assert.Equal(new[] { anulada.TarjetaRegaloId }, porEstado.Select(t => t.TarjetaRegaloId));

            var porEmail = await sut.ObtenerParaAdminAsync(email: "ana@");
            Assert.Equal(new[] { tarjeta.TarjetaRegaloId }, porEmail.Select(t => t.TarjetaRegaloId));

            var porCodigo = await sut.ObtenerParaAdminAsync(codigo: anulada.Codigo.ToLowerInvariant());
            Assert.Equal(new[] { anulada.TarjetaRegaloId }, porCodigo.Select(t => t.TarjetaRegaloId));

            var sinFiltros = await sut.ObtenerParaAdminAsync();
            Assert.Equal(2, sinFiltros.Count);
        }

        [Fact]
        public async Task ObtenerParaAdmin_CodigoInvalido_DevuelveVacioSinListarTodas()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedTarjetaRegalo(ctx);
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var resultado = await sut.ObtenerParaAdminAsync(codigo: "basura");

            Assert.Empty(resultado);
        }

        [Fact]
        public async Task ObtenerMovimientos_OrdenaDelMasRecienteAlMasViejo()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var tarjeta = TestDatabase.SeedTarjetaRegalo(ctx, montoInicial: 50000m, saldo: 30000m);
            var otra = TestDatabase.SeedTarjetaRegalo(ctx);
            var usuario = TestDatabase.SeedUsuario(ctx);
            var producto = TestDatabase.SeedProducto(ctx);
            var pedido = TestDatabase.SeedPedido(ctx, usuario, producto, 1);
            ctx.MovimientosTarjetaRegalo.AddRange(
                new MovimientoTarjetaRegalo
                {
                    TarjetaRegaloId = tarjeta.TarjetaRegaloId,
                    Tipo = TipoMovimientoTarjetaRegalo.Emision,
                    Monto = 50000m,
                    SaldoResultante = 50000m,
                    Fecha = DateTime.Now.AddHours(-2),
                    Detalle = "Alta"
                },
                new MovimientoTarjetaRegalo
                {
                    TarjetaRegaloId = tarjeta.TarjetaRegaloId,
                    Tipo = TipoMovimientoTarjetaRegalo.Canje,
                    Monto = 20000m,
                    SaldoResultante = 30000m,
                    Fecha = DateTime.Now.AddHours(-1),
                    Detalle = "Canje",
                    PedidoId = pedido.PedidoId
                },
                new MovimientoTarjetaRegalo
                {
                    TarjetaRegaloId = otra.TarjetaRegaloId,
                    Tipo = TipoMovimientoTarjetaRegalo.Emision,
                    Monto = 10000m,
                    SaldoResultante = 10000m,
                    Fecha = DateTime.Now
                });
            ctx.SaveChanges();
            var sut = Sut.TarjetaRegaloQuery(ctx);

            var movimientos = await sut.ObtenerMovimientosAsync(tarjeta.TarjetaRegaloId);

            Assert.Equal(2, movimientos.Count);
            Assert.Equal(TipoMovimientoTarjetaRegalo.Canje, movimientos[0].Tipo);
            Assert.Equal(pedido.PedidoId, movimientos[0].PedidoId);
            Assert.Equal(TipoMovimientoTarjetaRegalo.Emision, movimientos[1].Tipo);
        }
    }
}
