using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TiendaOnline.Application.Common.Interfaces;
using TiendaOnline.Application.Payment;
using TiendaOnline.Infrastructure.Persistence;

namespace TiendaOnline.E2E.Host
{
    /// <summary>
    /// Host de la app REAL (Program.cs) con Kestrel escuchando en un puerto libre
    /// de loopback: el browser de Playwright necesita HTTP de verdad, no el
    /// TestServer in-process de los tests de integración. La base es SQLite en un
    /// archivo temporal, con una conexión por contexto de EF: nunca se comparte
    /// una SqliteConnection entre threads (el seed de arranque, el fixture y los
    /// requests concurrentes del browser), porque el alta de funciones de EF sobre
    /// la misma conexión explota en paralelo. MP/Resend/Cloudinary van por fakes;
    /// la autenticación es la real (cookie + password hasheada), porque el punto
    /// de los smoke tests es recorrer el login real del usuario.
    /// </summary>
    public sealed class E2EWebApplicationFactory : WebApplicationFactory<Program>
    {
        public E2EPagoFalso Pagos { get; } = new();
        public E2EEmailFalso Emails { get; } = new();
        public E2EImagenFalso Imagenes { get; } = new();

        private readonly string _rutaBaseDeDatos =
            Path.Combine(Path.GetTempPath(), $"tienda-e2e-{Guid.NewGuid():N}.db");

        private readonly string _cadenaDeConexion;

        /// <summary>URL base del host vivo, ej: http://127.0.0.1:52844</summary>
        public string BaseUrl
        {
            get
            {
                var direcciones = Services
                    .GetRequiredService<IServer>()
                    .Features.Get<IServerAddressesFeature>()!
                    .Addresses;
                // Kestrel puede anunciar localhost o 127.0.0.1: la normalizo a 127.0.0.1
                // para que cookies y redirects no duden del host.
                return new UriBuilder(direcciones.Last()) { Host = "127.0.0.1" }.Uri.ToString().TrimEnd('/');
            }
        }

        // Misma cura que TestApp: AddHangfire puede reemplazar el JobStorage.Current
        // global y al morir la app lo deja envenenado para los tests que corran
        // después en el mismo proceso. Se captura al construir (ya seteado por el
        // static ctor del fixture) y se repone al morir.
        private readonly JobStorage? _jobStoragePrevio;

        public E2EWebApplicationFactory()
        {
            try
            {
                _jobStoragePrevio = JobStorage.Current;
            }
            catch (InvalidOperationException)
            {
                // Nunca se seteó: no hay nada que restaurar.
            }

            _cadenaDeConexion = new SqliteConnectionStringBuilder
            {
                DataSource = _rutaBaseDeDatos,
                Pooling = false,
            }.ToString();

            // Kestrel real en puerto dinámico de loopback. El WebApplicationFactory
            // de .NET 10 lo soporta nativamente con un solo host (sin el doble build
            // de utilería + Kestrel): program.Run arranca la app una sola vez, con el
            // seed de arranque terminado antes de que el fixture toque la base.
            UseKestrel(0);
        }

        /// <summary>
        /// Crea el esquema antes de que arranque el host (tocar Services lo inicia):
        /// el seed idempotente de Program.cs corre contra tablas existentes y no
        /// loguea el error de "DB no disponible" en cada corrida.
        /// </summary>
        public void CrearEsquema()
        {
            var options = new DbContextOptionsBuilder<TiendaContext>()
                .UseSqlite(_cadenaDeConexion)
                .Options;
            using var context = new E2ETiendaContext(options, new SesionSinUsuario());
            context.Database.EnsureCreated();

            // WAL: los requests concurrentes del browser (varios fetch del panel a
            // la vez) leen sin esperar al escritor único de SQLite.
            context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        private sealed class SesionSinUsuario : IUserSessionService
        {
            public int? GetUserId() => null;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Ambiente Development: el boot NO corre las migraciones (son SQL Server
            // y explotan en SQLite; el schema lo arma el fixture con EnsureCreated),
            // no aplica HSTS/HttpsRedirection (el browser habla http local) ni
            // desvía los errores a /Home/Error (un 500 muestra la excepción cruda).
            builder.UseEnvironment("Development");

            builder.ConfigureTestServices(services =>
            {
                // DB real de la app: SQLite en archivo temporal. EF abre su propia
                // conexión por contexto a partir de la cadena: nada de compartir una
                // SqliteConnection viva entre threads.
                services.RemoveAll(typeof(DbContextOptions<TiendaContext>));
                services.RemoveAll(typeof(TiendaContext));
                services.AddScoped<TiendaContext>(sp =>
                {
                    var session = sp.GetRequiredService<IUserSessionService>();
                    var options = new DbContextOptionsBuilder<TiendaContext>()
                        .UseSqlite(_cadenaDeConexion)
                        .Options;
                    return new E2ETiendaContext(options, session);
                });

                // Sin hosted services: el servidor de Hangfire corre en producción (storage SQL);
                // acá solo interesa el encolado de emails, que usa JobStorage.Current in-memory.
                services.RemoveAll<IHostedService>();
                services.AddHangfire(config => config.UseInMemoryStorage());

                // Los integrados con I/O externo van por fakes: nadie sale del proceso.
                // El tipo explícito es obligatorio: AddSingleton(Pagos) solo registraría
                // la clase concreta y el controller resolvería IPaymentService en null.
                services.RemoveAll<IPaymentService>();
                services.AddSingleton<IPaymentService>(Pagos);
                services.RemoveAll<IEmailService>();
                services.AddSingleton<IEmailService>(Emails);
                services.RemoveAll<IImagenService>();
                services.AddSingleton<IImagenService>(Imagenes);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                RestaurarStorage();
                LimpiarBaseDeDatos();
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            RestaurarStorage();
            LimpiarBaseDeDatos();
        }

        private void RestaurarStorage()
        {
            if (_jobStoragePrevio != null)
            {
                JobStorage.Current = _jobStoragePrevio;
            }
        }

        private void LimpiarBaseDeDatos()
        {
            foreach (var sufijo in new[] { "", "-wal", "-shm" })
            {
                try
                {
                    File.Delete(_rutaBaseDeDatos + sufijo);
                }
                catch (IOException)
                {
                    // Si el archivo sigue tomado, el SO lo limpia al terminar el proceso.
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
