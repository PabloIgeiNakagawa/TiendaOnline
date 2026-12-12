using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Tesoreria.Infrastructure.Persistence;

namespace Tesoreria.Tests.TestSupport
{
    /// <summary>
    /// Base SQLite in-memory sobre el TesoreriaContext real: esquema por
    /// EnsureCreated y plan de cuentas sembrado. Una conexión por test para que
    /// cada uno arranque con el libro vacío.
    /// </summary>
    public sealed class TestDatabase : IDisposable
    {
        private readonly SqliteConnection _connection;

        public TestDatabase(bool sembrarPlanDeCuentas = true)
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            using var context = CreateContext();
            context.Database.EnsureCreated();

            if (sembrarPlanDeCuentas)
                DbInitializer.SeedPlanDeCuentas(context);
        }

        public TesoreriaContext CreateContext()
            => new(new DbContextOptionsBuilder<TesoreriaContext>()
                .UseSqlite(_connection)
                .Options);

        /// <summary>Mapa código → id que usan los asientos (el espejo del seed).</summary>
        public static Dictionary<string, int> PlanDeCuentas(TesoreriaContext context)
            => context.Cuentas.AsNoTracking()
                .ToDictionary(c => c.Codigo, c => c.CuentaId, StringComparer.Ordinal);

        public void Dispose() => _connection.Dispose();
    }
}
