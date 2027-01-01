using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Avila.Api.Observability;

public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly string? _avilaConnectionString;
    private readonly string? _identityConnectionString;

    public DatabaseHealthCheck(IConfiguration configuration)
    {
        _avilaConnectionString = configuration.GetConnectionString("Avila");
        _identityConnectionString = configuration.GetConnectionString("Identity");
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_avilaConnectionString))
        {
            return HealthCheckResult.Degraded("Database connection is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_identityConnectionString))
        {
            return HealthCheckResult.Degraded("Identity database connection is not configured.");
        }

        try
        {
            await PingAsync(_avilaConnectionString, cancellationToken);
            await PingAsync(_identityConnectionString, cancellationToken);
            return HealthCheckResult.Healthy("Database is reachable.");
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy(
                "Database is not reachable.",
                exception);
        }
    }

    private static async Task PingAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
