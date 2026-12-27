namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// The API uses three runtime database roles: a read/evaluation role, an administrative write role
/// and a read-only audit role. Keeping them as separate data sources makes a connection-string
/// mistake fail in one capability instead of silently granting write access to the evaluator.
/// </summary>
public sealed class PlatformDatabases : IAsyncDisposable
{
    public PlatformDatabases(
        string? readerConnectionString,
        string? adminConnectionString,
        string? auditConnectionString)
    {
        this.Reader = new PlatformDatabase(readerConnectionString);
        this.Admin = new PlatformDatabase(adminConnectionString);
        this.Audit = new PlatformDatabase(auditConnectionString);
    }

    public PlatformDatabase Reader { get; }

    public PlatformDatabase Admin { get; }

    public PlatformDatabase Audit { get; }

    public async ValueTask DisposeAsync()
    {
        await this.Reader.DisposeAsync();
        await this.Admin.DisposeAsync();
        await this.Audit.DisposeAsync();
    }
}
