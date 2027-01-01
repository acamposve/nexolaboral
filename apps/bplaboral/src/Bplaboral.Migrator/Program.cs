using Bplaboral.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

string? connectionString =
    Environment.GetEnvironmentVariable("BPLABORAL_MIGRATOR_CONNECTION")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__Default");

if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine(
        "ConnectionStrings__Default (or BPLABORAL_MIGRATOR_CONNECTION) is required.");
    return 2;
}

var options = new DbContextOptionsBuilder<BplaboralDbContext>();
options.UseBplaboralNpgsql(new DatabaseOptions { ConnectionString = connectionString });

try
{
    await using var context = new BplaboralDbContext(options.Options);
    await context.Database.MigrateAsync();
    Console.WriteLine("bplaboral migrations complete.");
    return 0;
}
catch (Exception exception)
{
    // The connection string and its credentials must never reach the deployment log.
    Console.Error.WriteLine($"bplaboral migrator failed: {exception.GetType().Name}");
    return 1;
}