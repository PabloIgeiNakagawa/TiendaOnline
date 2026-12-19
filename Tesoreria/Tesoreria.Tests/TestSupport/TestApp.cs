using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tesoreria.Infrastructure.Persistence;

namespace Tesoreria.Tests.TestSupport
{
    /// <summary>
    /// Host de la app real (Program.cs) para tests de integración: SQLite
    /// in-memory sobre una única conexión viva y la API protegida con la misma
    /// clave compartida que usa la tienda. El esquema se crea antes de que
    /// arranque el host para que el seed del plan de cuentas del boot encuentre
    /// las tablas.
    /// </summary>
    public sealed class TestApp : WebApplicationFactory<Program>
    {
        public const string ApiKey = "clave-de-tests";
        public const string TiendaUrl = "https://tienda.test";

        private readonly SqliteConnection _connection;

        public TestApp()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            using var context = CreateContext();
            context.Database.EnsureCreated();
        }

        public TesoreriaContext CreateContext()
            => new(new DbContextOptionsBuilder<TesoreriaContext>()
                .UseSqlite(_connection)
                .Options);

        /// <summary>Client de la API con la clave compartida configurada.</summary>
        public HttpClient CreateClienteAutenticado()
        {
            var client = CreateClient();
            client.DefaultRequestHeaders.Add("X-Api-Key", ApiKey);
            return client;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");

            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Tesoreria:ApiKey"] = ApiKey,
                    ["Tienda:BaseUrl"] = TiendaUrl
                }));

            builder.ConfigureTestServices(services =>
            {
                // La app arranca con SQL Server: en tests el contexto usa la
                // misma conexión SQLite que el fixture para ver lo que siembran
                // los tests y el seed del boot.
                services.RemoveAll(typeof(DbContextOptions<TesoreriaContext>));
                services.RemoveAll(typeof(TesoreriaContext));
                services.AddScoped<TesoreriaContext>(_ => CreateContext());
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) _connection.Dispose();
        }
    }
}
