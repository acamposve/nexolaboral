namespace Avila.Api.Configuration;

/// <summary>
/// Public mount point for the API behind the shared platform edge. An empty value keeps the
/// historical root mount used by local development and the existing tests.
/// </summary>
public static class WebPathBase
{
    public const string ConfigurationKey = "Web:PathBase";
    public const string InvalidCode = "CONFIG_PATH_BASE_INVALID";

    /// <summary>
    /// Normalizes <c>Web:PathBase</c> to a leading slash without a trailing slash, or returns an
    /// empty string when the setting is absent. Rejects a path that could escape the public mount.
    /// </summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string trimmed = value.Trim();
        if (trimmed == "/")
        {
            return string.Empty;
        }

        string normalized = trimmed.TrimEnd('/');
        if (normalized.Length == 0
            || normalized[0] != '/'
            || normalized.Contains("//", StringComparison.Ordinal)
            || normalized.Contains("..", StringComparison.Ordinal)
            || normalized.Contains('?', StringComparison.Ordinal)
            || normalized.Contains('#', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(InvalidCode);
        }

        return normalized;
    }

    /// <summary>
    /// The session cookie is scoped to the public API prefix. Without a public path base it keeps
    /// the historical <c>/api</c> scope; with <c>/avila</c> it becomes <c>/avila/api</c>.
    /// </summary>
    public static string SessionCookiePath(string pathBase)
    {
        ArgumentNullException.ThrowIfNull(pathBase);
        return pathBase.Length == 0 ? "/api" : $"{pathBase}/api";
    }
}
