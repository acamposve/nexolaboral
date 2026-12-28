using Npgsql;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Classifies database failures so endpoints only answer <c>503 database_unavailable</c> for
/// transient conditions. A missing grant (SQLSTATE 42501), a missing table/column or any other
/// non-transient server/configuration error is a server fault: it must surface as a generic
/// <c>500 internal_error</c> instead of being presented as a retryable database outage.
/// </summary>
public static class DatabaseFailures
{
    public static bool IsTransient(Exception exception) =>
        exception switch
        {
            PlatformDatabaseUnavailableException => true,
            PostgresException postgres => IsTransientSqlState(postgres.SqlState),
            NpgsqlException => true,
            TimeoutException => true,
            _ => false,
        };

    public static bool IsNonTransient(Exception exception) =>
        exception is PostgresException postgres && !IsTransientSqlState(postgres.SqlState);

    public static string? SqlState(Exception exception) =>
        (exception as PostgresException)?.SqlState;

    private static bool IsTransientSqlState(string? sqlState) =>
        sqlState is not null
        && (sqlState.StartsWith("08", StringComparison.Ordinal)
            || sqlState is "40001" or "40P01" or "53300" or "55P03" or "57P01" or "57P02" or "57P03");
}
