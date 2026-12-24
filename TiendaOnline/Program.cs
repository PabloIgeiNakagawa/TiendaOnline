using Microsoft.EntityFrameworkCore;
using System.Globalization;
using TiendaOnline.Extensions;
using TiendaOnline.Filters;
using TiendaOnline.Hangfire;
using TiendaOnline.Health;
using TiendaOnline.Infrastructure.Persistence;
using TiendaOnline.ModelBinding;
using Hangfire;
using TiendaOnline.Application.Auditoria;
using TiendaOnline.Infrastructure.Services.Outbox;
using TiendaOnline.Application.Pedidos.Commands;
using TiendaOnline.Application.TarjetasRegalo;
using Microsoft.AspNetCore.DataProtection;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// Cultura única es-AR para TODO el server: la plata y las fechas vierten igual
// en cualquier pantalla. El JS usa es-AR explícito, hoy y siempre, sin depender de esta línea.
var culturaArgentina = new CultureInfo("es-AR");
CultureInfo.DefaultThreadCurrentCulture = culturaArgentina;
CultureInfo.DefaultThreadCurrentUICulture = culturaArgentina;

// Logging a archivo: la consola en shared hosting es un agujero negro.
// App_Data está bloqueada para HTTP: los logs solo se leen por FTP del sitio.
// Los niveles viven en código a propósito: el appsettings.Production.json del server no es controlado por el repo.
var carpetaLogs = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "logs");
Directory.CreateDirectory(carpetaLogs);

builder.Host.UseSerilog((context, loggerConfiguration) => loggerConfiguration
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning) // apaga el ruido por-request de ASP.NET/EF (incluye SQL con parámetros)
                                                               // El webhook de MercadoPago registra la consulta cruda (payload, firma) solo en Debug:
                                                               // nunca datos sensibles de terceros en el archivo de producción.
    .MinimumLevel.Override("TiendaOnline.Features.Pagos.PagosWebhookController", LogEventLevel.Debug)
    .Enrich.FromLogContext()
    .WriteTo.File(
        Path.Combine(carpetaLogs, "app-.log"),
        rollingInterval: RollingInterval.Day,        // un archivo por día: app-20261104.log
        retainedFileCountLimit: 30,                  // ~1 mes de retención, limpieza automática
        fileSizeLimitBytes: 50_000_000,              // cap duro por archivo para no llenar la cuota del hosting
        rollOnFileSizeLimit: true,
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {SourceContext}: {Message:lj} {Properties:j}{NewLine}{Exception}"));

// Busca las vistas en Features. El filtro global traduce las DomainException no
// manejadas a mensaje + redirect (ver Filters/DomainExceptionFilter).
// El binder de decimal acepta el punto invariant de los <input type="number">
// sin caer en la lectura es-AR (que toma el punto como separador de miles).
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add<DomainExceptionFilter>();
    o.ModelBinderProviders.Insert(0, new DecimalModelBinderProvider());
}).AddFeatureFolders();

// HttpContext  
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();

builder.Services.AddDbContext<TiendaContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        b => b.MigrationsAssembly("TiendaOnline.Infrastructure")
    ));

builder.Services.AddCustomSecurity(builder.Configuration); // Configura Cookies y Session
builder.Services.AddBusinessServices(builder.Configuration); // Registra todos tus Services
builder.Services.AddMemoryCache();
builder.Services.AddRateLimitingConfig(builder.Environment); // Rate limiting para endpoints críticos

// Health check de /health: app viva = puede leer la base. Lo golpea el paso
// final del deploy (publish.yml) y cualquier monitor externo.
builder.Services.AddHealthChecks()
    .AddCheck<ChequeoDeBaseDeDatos>("db");

// Llaves de DataProtection persistidas en App_Data del sitio: sobreviven recycles y deploys.
builder.Services.AddDataProtection()
    .SetApplicationName("TiendaOnline")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtection-Keys")));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();

    // Aplica a la DB las migraciones pendientes antes de servir requests.
    // Si la DB no responde al arrancar, se loguea y la app queda arriba.
    try
    {
        using (var scope = app.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TiendaContext>();
            context.Database.Migrate();
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Migraciones pendientes no aplicadas al arrancar (DB no disponible). Se reintenta en el próximo boot.");
    }
}

// Seed idempotente de AppSettings y de las zonas de envío (solo inserta lo que falta).
try
{
    using (var scope = app.Services.CreateScope())
    {
        var context = scope.ServiceProvider.GetRequiredService<TiendaContext>();
        DbInitializer.SeedSettings(context);
        DbInitializer.SeedZonasEnvio(context);
        DbInitializer.SeedMontosTarjetaRegalo(context);
    }
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Seed de configuración inicial falló al arrancar (DB no disponible). Se reintenta en el próximo boot.");
}

app.UseHttpsRedirection();
app.UseSecurityHeaders();
app.UseStaticFiles();

// Access log: una línea por request con status y duración. Va después de UseStaticFiles
// para que los assets estáticos (css/js/img) no llenen el log.
app.UseSerilogRequestLogging();

app.UseRouting();

app.UseSession(); // Para el carrito
app.UseAuthentication();
app.UseRateLimiter(); // Límites por usuario logueado o IP (necesita el User ya autenticado)
app.UseAuthorization();

app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = new[] { new HangfireDashboardAuthFilter() }
});

// Registro del job en el storage de Hangfire (SQL); si la DB no responde al
// arrancar, se loguea y se re-registra en el próximo boot (AddOrUpdate es idempotente).
try
{
    RecurringJob.AddOrUpdate<IPedidoVencimientoService>(
        "cancelar-pedidos-vencidos",
        x => x.CancelarPedidosVencidosAsync(),
        "*/5 * * * *");

    // Retención mensual del historial: día 1 a las 03:00. La ventana vive en
    // Auditoria:RetencionMeses (default 24 meses si la clave falta).
    RecurringJob.AddOrUpdate<IAuditoriaRetencionService>(
        "purgar-auditorias",
        x => x.PurgarAuditoriasAsync(),
        "0 3 1 * *");

    // Outbox de dinero hacia Tesorería: cada minuto empuja lo pendiente. Sin
    // Tesoreria:BaseUrl configurada el service no hace nada (eventos seguros en la tabla).
    // El job se registra por el tipo concreto para que el filtro
    // [DisableConcurrentExecution] de la implementación viaje en el MethodInfo;
    // la interfaz vive en Application, que no referencia Hangfire.
    RecurringJob.AddOrUpdate<OutboxPublisherService>(
        "publicar-eventos-tesoreria",
        x => x.PublicarPendientesAsync(CancellationToken.None),
        "* * * * *");

    // Gift cards: marca Vencida las tarjetas con fecha pasada (conserva el saldo
    // como registro; deja de poder canjearse) y vence las compras pendientes de
    // pago de más de 24 h (mismo plazo que un pedido).
    RecurringJob.AddOrUpdate<ITarjetaRegaloCommandService>(
        "vencer-tarjetas-regalo",
        x => x.MarcarVencidasAsync(CancellationToken.None),
        "0 4 * * *");

    RecurringJob.AddOrUpdate<ICompraTarjetaRegaloService>(
        "cancelar-compras-tarjeta-regalo-vencidas",
        x => x.CancelarVencidasAsync(CancellationToken.None),
        "*/15 * * * *");
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "No se pudo registrar el job 'cancelar-pedidos-vencidos' (DB no disponible al arrancar). Se re-registra en el próximo boot.");
}

// Health check del deploy/monitor: GET /health → 200 "Healthy" (con SELECT 1
// contra la DB) o 503 "Unhealthy". Anónimo a propósito; va antes de las rutas MVC.
app.MapHealthChecks("/health");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

// Punto de entrada explícito para WebApplicationFactory<Program> (tests de integración).
public partial class Program { }
