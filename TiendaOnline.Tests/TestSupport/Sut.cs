using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Ofertas;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.Infrastructure.Services.Auditoria;
using TiendaOnline.Infrastructure.Services.MovimientosStock;
using TiendaOnline.Infrastructure.Services.Pedidos;
using TiendaOnline.Infrastructure.Services.TarjetasRegalo;

namespace TiendaOnline.Tests.TestSupport
{
    /// <summary>
    /// Factory de los servicios bajo test: misma estructura de colaboradores
    /// que en producción, con logger nulo para no ensuciar el output.
    /// </summary>
    internal static class Sut
    {
        public static CreacionPedidoService CreacionPedido(
            TiendaContext ctx,
            IOfertaQueryService? ofertas = null,
            ITarjetaRegaloCommandService? tarjetas = null)
        {
            if (ofertas is null)
            {
                // El mock pelado devuelve null para el diccionario del batch;
                // el servicio real siempre entrega un dict (vacío = sin ofertas).
                var mock = new Mock<IOfertaQueryService>();
                mock.Setup(x => x.ObtenerOfertasVigentesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new Dictionary<int, OfertaVigenteDto>());
                ofertas = mock.Object;
            }

            return new(ctx, ofertas, new MovimientoStockCommandService(ctx, NullLogger<MovimientoStockCommandService>.Instance),
                tarjetas ?? TarjetaRegaloCommand(ctx),
                NullLogger<CreacionPedidoService>.Instance);
        }

        public static ConfirmacionPagoService ConfirmacionPago(TiendaContext ctx)
            => new(ctx,
                new MovimientoStockCommandService(ctx, NullLogger<MovimientoStockCommandService>.Instance),
                TarjetaRegaloCommand(ctx),
                NullLogger<ConfirmacionPagoService>.Instance);

        public static GestionTransferenciaService GestionTransferencia(
            TiendaContext ctx,
            Mock<IImagenService>? imagen = null,
            Mock<IAppSettingsService>? settings = null,
            int? userId = null)
            => new(ctx,
                new MovimientoStockCommandService(ctx, NullLogger<MovimientoStockCommandService>.Instance),
                TarjetaRegaloCommand(ctx),
                imagen?.Object ?? Mock.Of<IImagenService>(),
                settings?.Object ?? Mock.Of<IAppSettingsService>(),
                AuditoriaWriter(ctx, userId),
                NullLogger<GestionTransferenciaService>.Instance);

        public static EstadosPedidoService EstadosPedido(TiendaContext ctx, int? userId = null)
            => new(ctx,
                new MovimientoStockCommandService(ctx, NullLogger<MovimientoStockCommandService>.Instance),
                TarjetaRegaloCommand(ctx),
                AuditoriaWriter(ctx, userId),
                NullLogger<EstadosPedidoService>.Instance);

        public static AsignacionRepartidorService AsignacionRepartidor(TiendaContext ctx, int userId)
            => new(ctx, Session(userId), NullLogger<AsignacionRepartidorService>.Instance);

        public static UbicacionRepartidorService UbicacionRepartidor(TiendaContext ctx, int userId)
            => new(ctx, Session(userId));

        private static IUserSessionService Session(int? userId)
        {
            var session = new Mock<IUserSessionService>();
            session.Setup(x => x.GetUserId()).Returns(userId);
            return session.Object;
        }

        public static PedidoVencimientoService PedidoVencimiento(TiendaContext ctx, int? userId = null)
            => new(ctx, TarjetaRegaloCommand(ctx), AuditoriaWriter(ctx, userId), NullLogger<PedidoVencimientoService>.Instance);

        /// <summary>Servicio real de tarjetas con AppSettings mockeado (365 días por defecto).</summary>
        public static TarjetaRegaloCommandService TarjetaRegaloCommand(TiendaContext ctx, IAppSettingsService? settings = null)
        {
            if (settings is null)
            {
                var mock = new Mock<IAppSettingsService>();
                mock.Setup(x => x.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((string _, string porDefecto) => porDefecto);
                settings = mock.Object;
            }

            return new(ctx, settings, NullLogger<TarjetaRegaloCommandService>.Instance);
        }

        /// <summary>
        /// Writer de auditoría con la atribución que tendría una request de ese usuario
        /// (null = job/webhook: la fila se marca Sistema).
        /// </summary>
        private static AuditoriaWriter AuditoriaWriter(TiendaContext ctx, int? userId)
        {
            var session = new Mock<IUserSessionService>();
            session.Setup(x => x.GetUserId()).Returns(userId);
            return new AuditoriaWriter(ctx, session.Object);
        }

        public static Infrastructure.Services.Envios.EnvioQueryService EnvioQuery(
            TiendaContext ctx,
            IAppSettingsService? settings = null)
            => new(ctx, settings ?? SettingsPorDefecto(), NullLogger<Infrastructure.Services.Envios.EnvioQueryService>.Instance);

        public static Infrastructure.Services.Envios.EnvioCommandService EnvioCommand(
            TiendaContext ctx,
            IAppSettingsService? settings = null)
            => new(ctx, settings ?? SettingsPorDefecto(), NullLogger<Infrastructure.Services.Envios.EnvioCommandService>.Instance);

        /// <summary>AppSettings mockeado: GetValue devuelve siempre el default pedido.</summary>
        private static IAppSettingsService SettingsPorDefecto()
        {
            var mock = new Mock<IAppSettingsService>();
            mock.Setup(x => x.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string _, string porDefecto) => porDefecto);
            return mock.Object;
        }

        public static Infrastructure.Services.Productos.ProductoCommandService ProductoCommand(
            TiendaContext ctx,
            Mock<IImagenService>? imagen = null)
            => new(ctx, imagen?.Object ?? Mock.Of<IImagenService>(),
                NullLogger<Infrastructure.Services.Productos.ProductoCommandService>.Instance);

        public static Infrastructure.Services.Categorias.CategoriaCommandService CategoriaCommand(TiendaContext ctx)
            => new(ctx);

        public static Infrastructure.Services.Caracteristicas.CaracteristicaCommandService CaracteristicaCommand(TiendaContext ctx)
            => new(ctx, NullLogger<Infrastructure.Services.Caracteristicas.CaracteristicaCommandService>.Instance);

        public static Infrastructure.Services.Caracteristicas.CaracteristicaQueryService CaracteristicaQuery(TiendaContext ctx)
            => new(ctx);

        public static TarjetaRegaloQueryService TarjetaRegaloQuery(TiendaContext ctx)
            => new(ctx);

        public static MontoTarjetaRegaloService MontoTarjetaRegalo(TiendaContext ctx)
            => new(ctx);

        public static CompraTarjetaRegaloService CompraTarjetaRegalo(
            TiendaContext ctx,
            IAppSettingsService? settings = null,
            Mock<IImagenService>? imagen = null)
        {
            if (settings is null)
            {
                var mock = new Mock<IAppSettingsService>();
                mock.Setup(x => x.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((string _, string porDefecto) => porDefecto);
                settings = mock.Object;
            }

            return new(ctx, settings, imagen?.Object ?? Mock.Of<IImagenService>(),
                NullLogger<CompraTarjetaRegaloService>.Instance);
        }

        public static CompraTarjetaRegaloQueryService CompraTarjetaRegaloQuery(TiendaContext ctx, IAppSettingsService? settings = null)
        {
            if (settings is null)
            {
                var mock = new Mock<IAppSettingsService>();
                mock.Setup(x => x.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((string _, string porDefecto) => porDefecto);
                settings = mock.Object;
            }

            return new(ctx, settings);
        }
    }
}
