using Npgsql;

namespace Convenciones.Api.Infrastructure;

/// <summary>
/// Reads the TLS mode for the connection string assembled from the separate <c>Database__*</c> parts.
/// </summary>
internal static class DatabaseSslMode
{
    /// <summary>
    /// The historical deployment behaviour. A deployment that does not configure
    /// <c>Database__SslMode</c> keeps requiring TLS exactly as before.
    /// </summary>
    public const SslMode Default = SslMode.Require;

    public static SslMode Parse(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Default;
        }

        if (!Enum.TryParse<SslMode>(configured.Trim(), ignoreCase: true, out var mode)
            || !Enum.IsDefined(mode))
        {
            throw new InvalidOperationException(
                $"Database:SslMode '{configured}' is not valid. " +
                "Use Disable, Allow, Prefer, Require, VerifyCA or VerifyFull.");
        }

        return mode;
    }
}
