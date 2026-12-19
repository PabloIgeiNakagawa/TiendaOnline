using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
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

// Sesión propia del backoffice: la identidad llega firmada desde la tienda
// (token de corta vida validado con la clave compartida) y vive en esta cookie.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "Tesoreria.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        // SameSite Strict: el backoffice no se embebe ni se navega desde otro
        // sitio con sesión; corta CSRF sin token extra en cada request.
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.LoginPath = "/";
        options.AccessDeniedPath = "/";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);

        // La API del navegador responde 401/403 JSON en vez de redirigir al HTML.
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddDbContext<TesoreriaContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Clave compartida con la tienda: ingesta de eventos y firma del token de SSO (fail closed).
builder.Services.Configure<TesoreriaApiSettings>(builder.Configuration.GetSection("Tesoreria"));

// URL de la tienda para el botón "Volver a la tienda" del backoffice (la expone /api/auth/me).
builder.Services.Configure<TiendaSettings>(builder.Configuration.GetSection("Tienda"));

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

// El backoffice Angular se sirve desde wwwroot (build en CI, sin Node en el hosting).
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// La API acepta clave compartida (máquina: tienda) o cookie del backoffice.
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

// SSO desde la tienda: valida el token firmado, abre la cookie del backoffice y
// entra al panel. Sin token válido no hay sesión: vuelve a la pantalla de acceso.
app.MapGet("/sso", async (
    string? token,
    HttpContext http,
    Microsoft.Extensions.Options.IOptions<TesoreriaApiSettings> settings) =>
{
    var claims = TokenSso.Validar(token, settings.Value.ApiKey);
    if (claims is null)
        return Results.Redirect("/sin-acceso");

    var identidad = new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, claims.UsuarioId.ToString()),
        new Claim(ClaimTypes.Name, claims.Nombre),
        new Claim(ClaimTypes.Email, claims.Email),
        new Claim(ClaimTypes.Role, claims.Rol)
    }, CookieAuthenticationDefaults.AuthenticationScheme);

    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identidad));
    return Results.Redirect("/");
});

// SPA: cualquier ruta del backoffice cae en index.html; /api y /health nunca
// devuelven el shell (un endpoint inexistente sigue siendo 404).
app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/health"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var index = Path.Combine(app.Environment.WebRootPath ?? "", "index.html");
    if (!File.Exists(index))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(index);
});

app.Run();

// Punto de entrada explícito para WebApplicationFactory<Program> (tests de integración).
public partial class Program { }
