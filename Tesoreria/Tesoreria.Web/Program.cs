using Microsoft.EntityFrameworkCore;
using Tesoreria.Application.Common;
using Tesoreria.Application.Conciliacion;
using Tesoreria.Application.Contabilidad;
using Tesoreria.Application.Eventos;
using Tesoreria.Infrastructure.Persistence;
using Tesoreria.Infrastructure.Services.Conciliacion;
using Tesoreria.Infrastructure.Services.Contabilidad;
using Tesoreria.Infrastructure.Services.Eventos;
using Tesoreria.Web.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddDbContext<TesoreriaContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Clave compartida con la tienda para la ingesta de eventos (fail closed).
builder.Services.Configure<TesoreriaApiSettings>(builder.Configuration.GetSection("Tesoreria"));

builder.Services.AddScoped<IEventoIngestaService, EventoIngestaService>();
builder.Services.AddScoped<IAsientoQueryService, AsientoQueryService>();
builder.Services.AddSingleton<ICsvDeMovimientos, CsvDeMovimientos>();
builder.Services.AddScoped<IConciliacionService, ConciliacionService>();

var app = builder.Build();

// Migraciones automáticas en el deploy (mismo patrón que la tienda). En
// Development se aplican a mano; en Testing la base la crea el host de tests.
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    try
    {
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TesoreriaContext>();
        context.Database.Migrate();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Migraciones pendientes no aplicadas al arrancar (DB no disponible). Se reintenta en el próximo boot.");
    }
}

try
{
    using var scope = app.Services.CreateScope();
    var context = scope.ServiceProvider.GetRequiredService<TesoreriaContext>();
    DbInitializer.SeedPlanDeCuentas(context);
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Seed del plan de cuentas falló al arrancar (DB no disponible). Se reintenta en el próximo boot.");
}

app.UseMiddleware<ApiKeyMiddleware>();
app.MapControllers();

// Health anónimo para el deploy: app viva = puede leer la base.
app.MapGet("/health", async (TesoreriaContext db, CancellationToken ct) =>
{
    try
    {
        await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
        return Results.Text("Healthy");
    }
    catch
    {
        return Results.Text("Unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();

// Punto de entrada explícito para WebApplicationFactory<Program> (tests de integración).
public partial class Program { }
