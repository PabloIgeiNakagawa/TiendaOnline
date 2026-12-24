using TiendaOnline.Application.Common.Settings;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using QuestPDF.Infrastructure;
using TiendaOnline.Application.AdminOverview;
using TiendaOnline.Application.AppSettings;
using TiendaOnline.Application.Auditoria;
using TiendaOnline.Application.Auth;
using TiendaOnline.Application.Carritos;
using TiendaOnline.Application.Caracteristicas.Commands;
using TiendaOnline.Application.Caracteristicas.Queries;
using TiendaOnline.Application.Categorias.Commands;
using TiendaOnline.Application.Categorias.Queries;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Direcciones;
using TiendaOnline.Application.Envios;
using TiendaOnline.Application.Favoritos.Commands;
using TiendaOnline.Application.Favoritos.Queries;
using TiendaOnline.Application.Resenas.Commands;
using TiendaOnline.Application.Resenas.Queries;
using TiendaOnline.Application.Geo;
using TiendaOnline.Application.MovimientosStock.Commands;
using TiendaOnline.Application.MovimientosStock.Queries;
using TiendaOnline.Application.Ofertas;
using TiendaOnline.Application.Outbox;
using TiendaOnline.Application.Payment;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.Pedidos.Queries;
using TiendaOnline.Application.Productos.Commands;
using TiendaOnline.Application.Productos.Queries;
using TiendaOnline.Application.Reportes;
using TiendaOnline.Application.Seguridad;
using TiendaOnline.Application.TarjetasRegalo;
using TiendaOnline.Application.Tesoreria;
using TiendaOnline.Application.Usuarios.Commands;
using TiendaOnline.Application.Usuarios.Queries;
using TiendaOnline.Domain.Entities;
using TiendaOnline.Infrastructure.ExternalServices;
using TiendaOnline.Infrastructure.Services.AdminOverview;
using TiendaOnline.Infrastructure.Services.AppSettings;
using TiendaOnline.Infrastructure.Services.Auditoria;
using TiendaOnline.Infrastructure.Services.Auth;
using TiendaOnline.Infrastructure.Services.Carritos;
using TiendaOnline.Infrastructure.Services.Caracteristicas;
using TiendaOnline.Infrastructure.Services.Categorias;
using TiendaOnline.Infrastructure.Services.ComprobantePdf;
using TiendaOnline.Infrastructure.Services.Direcciones;
using TiendaOnline.Infrastructure.Services.Email;
using TiendaOnline.Infrastructure.Services.Envios;
using TiendaOnline.Infrastructure.Services.Favoritos;
using TiendaOnline.Infrastructure.Services.Resenas;
using TiendaOnline.Infrastructure.Services.Geo;
using Resend;
using TiendaOnline.Infrastructure.Services.MercadoPago;
using TiendaOnline.Infrastructure.Services.MovimientosStock;
using TiendaOnline.Infrastructure.Services.Ofertas;
using TiendaOnline.Infrastructure.Services.Outbox;
using TiendaOnline.Infrastructure.Services.Pedidos;
using TiendaOnline.Infrastructure.Services.Productos;
using TiendaOnline.Infrastructure.Services.Reportes;
using TiendaOnline.Infrastructure.Services.TarjetasRegalo;
using TiendaOnline.Infrastructure.Services.Tesoreria;
using TiendaOnline.Infrastructure.Services.Usuarios;

namespace TiendaOnline.Extensions
{
    public static class StartupServiceExtensions
    {
        static StartupServiceExtensions()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        public static IServiceCollection AddBusinessServices(this IServiceCollection services, IConfiguration configuration)
        {
            // Mapear AppSettings a Clases (IOptions)
            services.Configure<ResendSettings>(configuration.GetSection("Resend"));
            services.Configure<CloudinarySettings>(configuration.GetSection("CloudinarySettings"));
            services.Configure<MercadoPagoSettings>(configuration.GetSection("MercadoPago"));
            services.Configure<GoogleKeys>(configuration.GetSection("GoogleKeys"));
            services.Configure<GeorefSettings>(configuration.GetSection("Georef"));
            services.Configure<AuditoriaSettings>(configuration.GetSection("Auditoria"));
            services.Configure<TesoreriaSettings>(configuration.GetSection("Tesoreria"));
            services.Configure<GlobalSettings>(o => o.SiteUrl = configuration["SiteUrl"] ?? "");

            // Hangfire
            services.AddHangfire(config => config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UseSqlServerStorage(configuration.GetConnectionString("DefaultConnection")));

            services.AddHangfireServer();

            // Servicios base
            services.AddScoped<IUsuarioQueryService, UsuarioQueryService>();
            services.AddScoped<IUsuarioCommandService, UsuarioCommandService>();
            services.AddScoped<IDosFactoresService, DosFactoresService>();
            services.AddScoped<IRolQueryService, RolQueryService>();
            services.AddScoped<IProductoQueryService, ProductoQueryService>();
            services.AddScoped<IProductoCommandService, ProductoCommandService>();
            services.AddScoped<ICategoriaQueryService, CategoriaQueryService>();
            services.AddScoped<ICategoriaCommandService, CategoriaCommandService>();
            services.AddScoped<ICaracteristicaQueryService, CaracteristicaQueryService>();
            services.AddScoped<ICaracteristicaCommandService, CaracteristicaCommandService>();
            services.AddScoped<IOfertaQueryService, OfertaQueryService>();
            services.AddScoped<IOfertaCommandService, OfertaCommandService>();
            services.AddScoped<IFavoritoQueryService, FavoritoQueryService>();
            services.AddScoped<IFavoritoCommandService, FavoritoCommandService>();
            services.AddScoped<IResenaQueryService, ResenaQueryService>();
            services.AddScoped<IResenaCommandService, ResenaCommandService>();
            // El carrito reside según quién mira: logueado → BD (sobrevive la sesión),
            // anónimo → session. Al loguear, la fusión de sesión→BD la arma el migrador.
            services.AddScoped<SessionCarritoStorage>();
            services.AddScoped<DbCarritoStorage>();
            services.AddScoped<ICarritoStorage, RoutingCarritoStorage>();
            services.AddScoped<ICarritoSesionMigrador, CarritoSesionMigrador>();
            services.AddScoped<ICarritoService, CarritoService>();
            services.AddScoped<IPedidoQueryService, PedidoQueryService>();
            services.AddScoped<ICreacionPedidoService, CreacionPedidoService>();
            services.AddScoped<IConfirmacionPagoService, ConfirmacionPagoService>();
            services.AddScoped<IGestionTransferenciaService, GestionTransferenciaService>();
            services.AddScoped<IEstadosPedidoService, EstadosPedidoService>();
            services.AddScoped<IAsignacionRepartidorService, AsignacionRepartidorService>();
            services.AddScoped<IUbicacionRepartidorService, UbicacionRepartidorService>();
            services.AddScoped<IPedidoVencimientoService, PedidoVencimientoService>();
            services.AddScoped<IMontoTarjetaRegaloService, MontoTarjetaRegaloService>();
            services.AddScoped<ITarjetaRegaloQueryService, TarjetaRegaloQueryService>();
            services.AddScoped<ITarjetaRegaloCommandService, TarjetaRegaloCommandService>();
            services.AddScoped<ICompraTarjetaRegaloService, CompraTarjetaRegaloService>();
            services.AddScoped<ICompraTarjetaRegaloQueryService, CompraTarjetaRegaloQueryService>();
            // Publicador del outbox hacia Tesorería: job propio, cliente HTTP con
            // timeout corto para que una URL caída no retenga el lote del minuto.
            // Se registra el tipo concreto (y la interfaz apunta a él) porque el
            // filtro [DisableConcurrentExecution] vive en la implementación y
            // Hangfire lo resuelve por el MethodInfo del job.
            services.AddHttpClient("Tesoreria", c => c.Timeout = TimeSpan.FromSeconds(15));
            services.AddScoped<OutboxPublisherService>();
            services.AddScoped<IOutboxPublisherService>(sp => sp.GetRequiredService<OutboxPublisherService>());
            // SSO del backoffice: misma clave compartida del outbox, sin secreto extra.
            services.AddScoped<ITesoreriaSsoService, TesoreriaSsoService>();
            services.AddScoped<IEnvioQueryService, EnvioQueryService>();
            services.AddScoped<IEnvioCommandService, EnvioCommandService>();
            services.AddScoped<IGeoService, GeoService>();
            services.AddScoped<IDireccionService, DireccionService>();
            services.AddScoped<IPaymentService, MercadoPagoService>();

            // Email
            services.AddOptions<ResendClientOptions>().Configure(o =>
            {
                o.ApiToken = configuration["Resend:ApiKey"] ?? "";
            });
            services.AddHttpClient<ResendClient>();
            services.AddTransient<IResend, ResendClient>();
            services.AddScoped<IEmailService, ResendEmailService>();

            // Administración
            services.AddScoped<IAdminOverviewService, AdminOverviewService>();
            services.AddScoped<IReportesService, ReportesService>();
            services.AddScoped<IAuditoriaService, AuditoriaService>();
            services.AddScoped<IAuditoriaRetencionService, AuditoriaRetencionService>();
            // Contexto del request para las filas de auditoría (IP, agente, traza).
            // Fuera de un request, como en los jobs de Hangfire, queda en Sistema.
            services.AddScoped<IAuditoriaContexto, AuditoriaContexto>();
            // Las transiciones con ExecuteUpdateAsync no pasan por el ChangeTracker:
            // el writer escribe su fila en la misma transacción del cambio.
            services.AddScoped<IAuditoriaWriter, AuditoriaWriter>();
            services.AddScoped<IMovimientoStockCommandService, MovimientoStockCommandService>();
            services.AddScoped<IMovimientoStockQueryService, MovimientoStockQueryService>();
            services.AddScoped<IAppSettingsService, AppSettingsService>();
            services.AddScoped<IComprobantePdfService, ComprobantePdfService>();

            // Autenticación y Sesión de Usuario
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IRecuperacionPasswordService, RecuperacionPasswordService>();
            // Servicio para manejar la sesión del usuario
            services.AddScoped<IUserSessionService, UserSessionService>();
            // El servicio de Cloudinary (Interfaz en Domain, Implementación en Infrastructure)
            services.AddScoped<IImagenService, CloudinaryService>();

            // PasswordHasher (Usando la entidad del Domain)
            services.AddSingleton<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();

            return services;
        }
    }
}
