using Microsoft.AspNetCore.Http;

namespace Bplaboral.Web.Configuration;

/// <summary>
/// Public mount point for the application behind the shared platform edge. An empty value keeps
/// the historical root mount used by local development and the existing web tests.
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

        string normalized = value.Trim().TrimEnd('/');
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
    /// Prefixes an internal absolute path with the request's public path base. With the setting
    /// absent the result is unchanged, so existing redirects and tests keep their contract.
    /// </summary>
    public static string PublicPath(HttpContext context, string path)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(path);

        string pathBase = context.Request.PathBase.Value ?? string.Empty;
        return pathBase.Length == 0 ? path : pathBase + path;
    }
}