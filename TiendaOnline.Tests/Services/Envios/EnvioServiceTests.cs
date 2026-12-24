using Microsoft.EntityFrameworkCore;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Envios;
using TiendaOnline.Domain.Exceptions;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Envios;
using TiendaOnline.Tests.TestSupport;

namespace TiendaOnline.Tests.Services.Envios
{
    /// <summary>
    /// Tests de la cotización de envío: la tarifa sale de la tabla de zonas que edita
    /// el admin, contra la DB real (SQLite in-memory). El match de provincia es
    /// insensible a mayúsculas y espacios.
    /// </summary>
    public class EnvioQueryServiceTests
    {
        [Fact]
        public async Task Cotizar_ZonaExistente_DevuelveCostoDeLaZona()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var sut = Sut.EnvioQuery(ctx);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba");

            Assert.True(cotizacion.Permitida);
            Assert.False(cotizacion.EsCostoDefecto);
            Assert.Equal(1200m, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_CasingYEspaciosDistintos_MatcheaIgual()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Buenos Aires", costo: 800m);
            var sut = Sut.EnvioQuery(ctx);

            // El cliente manda la provincia con casing distintos al seed.
            var cotizacion = await sut.CotizarEnvioAsync("  buenos aires  ");

            Assert.True(cotizacion.Permitida);
            Assert.False(cotizacion.EsCostoDefecto);
            Assert.Equal(800m, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_ProvinciaSinFila_UsaCostoInicialPorDefecto()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Mendoza", costo: 900m); // otra zona, no esta
            var sut = Sut.EnvioQuery(ctx);

            var cotizacion = await sut.CotizarEnvioAsync("Catamarca");

            Assert.True(cotizacion.Permitida);
            Assert.True(cotizacion.EsCostoDefecto);
            Assert.Equal(DbInitializer.CostoEnvioInicial, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_ProvinciaNulaOVacia_CostoInicial()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.EnvioQuery(ctx);

            var nula = await sut.CotizarEnvioAsync(null);
            var vacia = await sut.CotizarEnvioAsync("");

            Assert.True(nula.Permitida);
            Assert.True(nula.EsCostoDefecto);
            Assert.Equal(DbInitializer.CostoEnvioInicial, nula.Costo);
            Assert.Equal(DbInitializer.CostoEnvioInicial, vacia.Costo);
        }

        [Fact]
        public async Task Cotizar_ZonaDesactivada_NoEstaPermitida()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Formosa", costo: 700m, activa: false);
            var sut = Sut.EnvioQuery(ctx);

            var cotizacion = await sut.CotizarEnvioAsync("Formosa");

            Assert.False(cotizacion.Permitida);
        }

        [Fact]
        public async Task Cotizar_SubtotalAlcanzaUmbral_CostoCeroYEnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("50000");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba", subtotal: 50000m);

            Assert.True(cotizacion.Permitida);
            Assert.True(cotizacion.EnvioGratis);
            Assert.Equal(0m, cotizacion.Costo);
            Assert.Equal(50000m, cotizacion.EnvioGratisDesde);
        }

        [Fact]
        public async Task Cotizar_SubtotalDecimalSobreUmbralDecimal_EsEnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("60000.50");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba", subtotal: 60000.50m);

            Assert.True(cotizacion.EnvioGratis);
            Assert.Equal(0m, cotizacion.Costo);
            Assert.Equal(60000.50m, cotizacion.EnvioGratisDesde);
        }

        [Fact]
        public async Task Cotizar_SubtotalMenorAlUmbral_CobraLaZona()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("50000");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba", subtotal: 49999m);

            Assert.True(cotizacion.Permitida);
            Assert.False(cotizacion.EnvioGratis);
            Assert.Equal(1200m, cotizacion.Costo);
            Assert.Equal(50000m, cotizacion.EnvioGratisDesde);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("")]
        [InlineData("no-es-numero")]
        [InlineData("-500")]
        public async Task Cotizar_UmbralDeshabilitado_CobraLaZonaAunqueElSubtotalSeaAlto(string umbral)
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns(umbral);
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba", subtotal: 999999m);

            Assert.False(cotizacion.EnvioGratis);
            Assert.Equal(1200m, cotizacion.Costo);
            Assert.Equal(0m, cotizacion.EnvioGratisDesde);
        }

        [Fact]
        public async Task Cotizar_ZonaDesactivada_ConSubtotalSobreUmbral_SigueBloqueada()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Formosa", costo: 700m, activa: false);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("1000");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Formosa", subtotal: 50000m);

            Assert.False(cotizacion.Permitida);
            Assert.False(cotizacion.EnvioGratis);
            Assert.Equal(700m, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_ProvinciaSinFila_ConSubtotalSobreUmbral_EsEnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Mendoza", costo: 900m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("1000");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Catamarca", subtotal: 50000m);

            Assert.True(cotizacion.Permitida);
            Assert.True(cotizacion.EsCostoDefecto);
            Assert.True(cotizacion.EnvioGratis);
            Assert.Equal(0m, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_ZonaConCostoCero_EsEnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "San Luis", costo: 0m);
            var sut = Sut.EnvioQuery(ctx);

            var cotizacion = await sut.CotizarEnvioAsync("San Luis", subtotal: 100m);

            Assert.True(cotizacion.EnvioGratis);
            Assert.Equal(0m, cotizacion.Costo);
        }

        [Fact]
        public async Task Cotizar_SubtotalNegativo_NoAplicaEnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedZonaEnvio(ctx, "Córdoba", costo: 1200m);
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("1000");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var cotizacion = await sut.CotizarEnvioAsync("Córdoba", subtotal: -100m);

            Assert.False(cotizacion.EnvioGratis);
            Assert.Equal(1200m, cotizacion.Costo);
        }

        [Fact]
        public async Task ObtenerEnvioGratisDesde_ValorNumerico_DevuelveElUmbral()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns(" 25000.50 ");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var umbral = await sut.ObtenerEnvioGratisDesdeAsync();

            Assert.Equal(25000.50m, umbral);
        }

        [Fact]
        public async Task ObtenerEnvioGratisDesde_ValorInvalido_DevuelveCero()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(x => x.GetValue(AppSettingsKeys.EnviosEnvioGratisDesde, It.IsAny<string>())).Returns("basura");
            var sut = Sut.EnvioQuery(ctx, settings.Object);

            var umbral = await sut.ObtenerEnvioGratisDesdeAsync();

            Assert.Equal(0m, umbral);
        }
    }

    public class EnvioCommandServiceTests
    {
        [Fact]
        public async Task Guardar_CambiaCostoYEstado()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var zona = TestDatabase.SeedZonaEnvio(ctx, "Santa Fe", costo: 500m, activa: true);
            var sut = Sut.EnvioCommand(ctx);

            await sut.GuardarZonaAsync(zona.ZonaEnvioId, costo: 950m, activa: false);

            using var verify = db.CreateContext();
            var zonaDb = await verify.ZonasEnvio.AsNoTracking().SingleAsync(z => z.ZonaEnvioId == zona.ZonaEnvioId);
            Assert.Equal(950m, zonaDb.Costo);
            Assert.False(zonaDb.Activa);
        }

        [Fact]
        public async Task Guardar_CostoCero_EsValido_EnvioGratis()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var zona = TestDatabase.SeedZonaEnvio(ctx, "Tucumán", costo: 500m);
            var sut = Sut.EnvioCommand(ctx);

            await sut.GuardarZonaAsync(zona.ZonaEnvioId, costo: 0m, activa: true);

            using var verify = db.CreateContext();
            var zonaDb = await verify.ZonasEnvio.AsNoTracking().SingleAsync(z => z.ZonaEnvioId == zona.ZonaEnvioId);
            Assert.Equal(0m, zonaDb.Costo);
        }

        [Fact]
        public async Task Guardar_CostoNegativo_LanzaEnvioNoValido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var zona = TestDatabase.SeedZonaEnvio(ctx, "Salta", costo: 500m);
            var sut = Sut.EnvioCommand(ctx);

            await Assert.ThrowsAsync<EnvioNoValidoException>(
                () => sut.GuardarZonaAsync(zona.ZonaEnvioId, costo: -1m, activa: true));
        }

        [Fact]
        public async Task Guardar_ZonaInexistente_LanzaEnvioNoValido()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var sut = Sut.EnvioCommand(ctx);

            await Assert.ThrowsAsync<EnvioNoValidoException>(
                () => sut.GuardarZonaAsync(999, costo: 500m, activa: true));
        }

        [Fact]
        public async Task GuardarEnvioGratis_ActualizaFilaExistenteYRefrescaCache()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedAppSetting(ctx, AppSettingsKeys.EnviosEnvioGratisDesde, "0");
            var settings = new Mock<IAppSettingsService>();
            var sut = Sut.EnvioCommand(ctx, settings.Object);

            await sut.GuardarEnvioGratisDesdeAsync(50000m);

            using var verify = db.CreateContext();
            var setting = await verify.AppSettings.AsNoTracking()
                .SingleAsync(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde);
            Assert.Equal("50000", setting.Value);
            settings.Verify(x => x.RefreshCache(), Times.Once);
        }

        [Fact]
        public async Task GuardarEnvioGratis_FilaInexistente_LaCreaComoNumber()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            var settings = new Mock<IAppSettingsService>();
            var sut = Sut.EnvioCommand(ctx, settings.Object);

            await sut.GuardarEnvioGratisDesdeAsync(25000.5m);

            using var verify = db.CreateContext();
            var setting = await verify.AppSettings.AsNoTracking()
                .SingleAsync(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde);
            Assert.Equal("25000.5", setting.Value);
            Assert.Equal("Envios", setting.Group);
            Assert.Equal("number", setting.Type);
            settings.Verify(x => x.RefreshCache(), Times.Once);
        }

        [Fact]
        public async Task GuardarEnvioGratis_Cero_DesactivaElUmbral()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedAppSetting(ctx, AppSettingsKeys.EnviosEnvioGratisDesde, "50000");
            var settings = new Mock<IAppSettingsService>();
            var sut = Sut.EnvioCommand(ctx, settings.Object);

            await sut.GuardarEnvioGratisDesdeAsync(0m);

            using var verify = db.CreateContext();
            var setting = await verify.AppSettings.AsNoTracking()
                .SingleAsync(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde);
            Assert.Equal("0", setting.Value);
            settings.Verify(x => x.RefreshCache(), Times.Once);
        }

        [Fact]
        public async Task GuardarEnvioGratis_Negativo_LanzaEnvioNoValidoYNoTocaLaBase()
        {
            using var db = new TestDatabase();
            await using var ctx = db.CreateContext();
            TestDatabase.SeedAppSetting(ctx, AppSettingsKeys.EnviosEnvioGratisDesde, "50000");
            var settings = new Mock<IAppSettingsService>();
            var sut = Sut.EnvioCommand(ctx, settings.Object);

            await Assert.ThrowsAsync<EnvioNoValidoException>(
                () => sut.GuardarEnvioGratisDesdeAsync(-1m));

            using var verify = db.CreateContext();
            var setting = await verify.AppSettings.AsNoTracking()
                .SingleAsync(s => s.Key == AppSettingsKeys.EnviosEnvioGratisDesde);
            Assert.Equal("50000", setting.Value);
            settings.Verify(x => x.RefreshCache(), Times.Never);
        }
    }
}
