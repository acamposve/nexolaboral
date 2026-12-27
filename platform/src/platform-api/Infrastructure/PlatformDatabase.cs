using Npgsql;

namespace NexoLaboral.Platform.Api.Infrastructure;

public sealed record PlatformDatabaseReadiness(bool DatabaseAvailable, bool SchemaReady);

public sealed class PlatformDatabaseUnavailableException : Exception
{
    public PlatformDatabaseUnavailableException()
        : base("The platform database is not configured.")
    {
    }
}

public sealed class PlatformDatabase : IAsyncDisposable
{
    private readonly NpgsqlDataSource? dataSource;

    public PlatformDatabase(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        NpgsqlConnectionStringBuilder builder = new(connectionString)
        {
            ApplicationName = "nexolaboral-platform-api",

            // Npgsql 10 defaults to trying GSSAPI/Kerberos before falling back. The runtime
            // image does not ship libgssapi and the platform does not use Kerberos; disable the
            // negotiation so it does not log a harmless but confusing library error.
            GssEncryptionMode = GssEncryptionMode.Disable,
        };

        this.dataSource = NpgsqlDataSource.Create(builder.ConnectionString);
    }

    public bool IsConfigured => this.dataSource is not null;

    public async Task<PlatformDatabaseReadiness> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        if (this.dataSource is null)
        {
            return new PlatformDatabaseReadiness(false, false);
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            await using NpgsqlConnection connection = await this.dataSource.OpenConnectionAsync(timeout.Token);
            await using NpgsqlCommand command = new(
                "SELECT to_regclass('platform.tenants') IS NOT NULL",
                connection)
            {
                CommandTimeout = 3,
            };

            bool schemaReady = (bool?)await command.ExecuteScalarAsync(timeout.Token) ?? false;
            return new PlatformDatabaseReadiness(true, schemaReady);
        }
        catch (Exception exception) when (
            exception is NpgsqlException
                or TimeoutException
                or OperationCanceledException)
        {
            return new PlatformDatabaseReadiness(false, false);
        }
    }

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (this.dataSource is null)
        {
            throw new PlatformDatabaseUnavailableException();
        }

        return await this.dataSource.OpenConnectionAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() =>
        this.dataSource?.DisposeAsync() ?? ValueTask.CompletedTask;
}
