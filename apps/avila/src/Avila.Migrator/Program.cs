using Avila.Modules.Administration;
using Avila.Modules.Billing;
using Avila.Modules.Inventory;
using Avila.Modules.Ledger;
using Avila.Modules.Purchasing;
using Avila.Modules.Sales;
using Avila.Platform.Identity;
using Avila.Platform.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

string? connectionString = Environment.GetEnvironmentVariable("AVILA_MIGRATOR_CONNECTION")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__Avila");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine(
        "AVILA_MIGRATOR_CONNECTION (or ConnectionStrings__Avila) is required.");
    return 2;
}

string grantsPath = Environment.GetEnvironmentVariable("AVILA_GRANTS_SQL_PATH")
    ?? Path.Combine(AppContext.BaseDirectory, "ops", "postgres", "grants.sql");

try
{
    // Same order as tests/Avila.ProductionTests/ProductionFixture.cs: module schemas first,
    // platform's RLS-registry migrations after the module tables they reference, identity last.
    await MigrateAsync<AdministrationDbContext>(
        connectionString,
        "admin",
        options => new AdministrationDbContext(options));
    await MigrateAsync<InventoryDbContext>(
        connectionString,
        "inventory",
        options => new InventoryDbContext(options));
    await MigrateAsync<SalesDbContext>(
        connectionString,
        "sales",
        options => new SalesDbContext(options));
    await MigrateAsync<BillingDbContext>(
        connectionString,
        "billing",
        options => new BillingDbContext(options));
    await MigrateAsync<PurchasingDbContext>(
        connectionString,
        "purchasing",
        options => new PurchasingDbContext(options));
    await MigrateAsync<LedgerDbContext>(
        connectionString,
        "accounting",
        options => new LedgerDbContext(options));
    await MigrateAsync<PlatformDbContext>(
        connectionString,
        "platform",
        options => new PlatformDbContext(options));
    await MigrateAsync<IdentityDbContext>(
        connectionString,
        "identity",
        options => new IdentityDbContext(options));

    if (!File.Exists(grantsPath))
    {
        throw new FileNotFoundException(
            "The explicit grant script was not found.",
            grantsPath);
    }

    await ApplyGrantsAsync(connectionString, grantsPath);
    Console.WriteLine("avila migrations and grants complete.");
    return 0;
}
catch (Exception exception)
{
    // Connection strings and credentials must never reach the deployment log.
    Console.Error.WriteLine($"avila migrator failed: {exception.GetType().Name}");
    return 1;
}

static async Task MigrateAsync<TContext>(
    string connectionString,
    string schema,
    Func<DbContextOptions<TContext>, TContext> createContext)
    where TContext : DbContext
{
    var options = new DbContextOptionsBuilder<TContext>()
        .UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
        .Options;

    await using TContext context = createContext(options);
    await context.Database.MigrateAsync();
    Console.WriteLine($"{schema}: migrations complete.");
}

static async Task ApplyGrantsAsync(string connectionString, string grantsPath)
{
    string sql = await File.ReadAllTextAsync(grantsPath);
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}
