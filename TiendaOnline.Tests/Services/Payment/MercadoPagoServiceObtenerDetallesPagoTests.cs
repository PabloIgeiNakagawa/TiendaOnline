using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Common.Settings;
using TiendaOnline.Infrastructure.Services.MercadoPago;
using Xunit;

namespace TiendaOnline.Tests.Services.Payment
{
    /// <summary>
    /// Consulta de pagos en MercadoPago: el payment_id llega del query string del
    /// retorno y antes de tocar el SDK se valida que sea numérico (un valor no
    /// numérico devolvía 500 por long.Parse y logueaba Error como si MP fallara).
    /// </summary>
    public class MercadoPagoServiceObtenerDetallesPagoTests
    {
        private sealed class LoggerCapturador : ILogger<MercadoPagoService>
        {
            public List<(LogLevel Nivel, string Mensaje)> Registros { get; } = new();

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
                => Registros.Add((logLevel, formatter(state, exception)));
        }

        private static (MercadoPagoService Servicio, LoggerCapturador Logger) CrearSut()
        {
            var logger = new LoggerCapturador();
            var servicio = new MercadoPagoService(
                Options.Create(new MercadoPagoSettings()),
                Mock.Of<IAppSettingsService>(),
                logger);
            return (servicio, logger);
        }

        [Fact]
        public async Task ObtenerDetallesPago_PaymentIdNoNumerico_DevuelveNullConWarning()
        {
            var (sut, logger) = CrearSut();

            var resultado = await sut.ObtenerDetallesPagoAsync("no-es-numerico");

            Assert.Null(resultado);
            var registro = Assert.Single(logger.Registros);
            Assert.Equal(LogLevel.Warning, registro.Nivel);
            Assert.DoesNotContain(logger.Registros, r => r.Nivel == LogLevel.Error);
        }
    }
}
