namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Purges expired idempotency records on the platform_admin connection. The job is best-effort:
/// a failed cycle logs and waits for the next interval, it never crashes the host. Purging is
/// safe because ExecuteIdempotentAsync already treats an expired row as absent (it deletes it and
/// runs the mutation again), so removing expired rows only moves that branch from lazy to eager.
/// </summary>
public sealed class IdempotencyRetentionJob : BackgroundService
{
    private readonly PlatformDatabases databases;
    private readonly IdempotencyRetentionOptions options;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<IdempotencyRetentionJob> logger;

    public IdempotencyRetentionJob(
        PlatformDatabases databases,
        Microsoft.Extensions.Options.IOptions<IdempotencyRetentionOptions> options,
        TimeProvider timeProvider,
        ILogger<IdempotencyRetentionJob> logger)
    {
        this.databases = databases;
        this.options = options.Value;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The first pass runs shortly after startup so a stage container that restarts often still
        // makes progress; subsequent passes follow the configured interval.
        TimeSpan interval = TimeSpan.FromSeconds(Math.Max(30, this.options.IntervalSeconds));
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(15));

        try
        {
            if (await timer.WaitForNextTickAsync(CancellationToken.None))
            {
                await this.PurgeOnceAsync(CancellationToken.None);
            }

            using PeriodicTimer steadyTimer = new(interval);
            while (await steadyTimer.WaitForNextTickAsync(CancellationToken.None))
            {
                await this.PurgeOnceAsync(CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown: nothing to flush, the purge is idempotent.
        }
    }

    internal async Task<int> PurgeOnceAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset cutoff = this.timeProvider.GetUtcNow()
            - TimeSpan.FromMinutes(Math.Max(0, this.options.GracePeriodMinutes));

        try
        {
            await using Npgsql.NpgsqlConnection connection =
                await this.databases.Admin.OpenConnectionAsync(cancellationToken);

            await using Npgsql.NpgsqlCommand command = new(
                """
                DELETE FROM platform.idempotency_keys
                WHERE expires_at < @cutoff
                """,
                connection)
            {
                CommandTimeout = 30,
            };
            command.Parameters.Add(new Npgsql.NpgsqlParameter("cutoff", NpgsqlTypes.NpgsqlDbType.TimestampTz)
            {
                Value = cutoff,
            });

            int deleted = await command.ExecuteNonQueryAsync(cancellationToken);
            if (deleted > 0)
            {
                this.logger.LogInformation(
                    "Idempotency retention purged {DeletedRows} expired rows (cutoff {Cutoff:O}).",
                    deleted,
                    cutoff);
            }

            return deleted;
        }
        catch (Exception exception) when (
            exception is Npgsql.NpgsqlException or TimeoutException
                or System.OperationCanceledException)
        {
            this.logger.LogWarning(
                "Idempotency retention purge skipped: {ExceptionType}",
                exception.GetType().Name);
            return 0;
        }
    }
}
