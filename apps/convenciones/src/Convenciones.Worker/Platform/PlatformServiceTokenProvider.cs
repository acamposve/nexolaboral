namespace Convenciones.Worker.Platform;

/// <summary>
/// Resolves the current v1 service token on every evaluation. A file source lets the platform
/// rotate the token without rebuilding or restarting the worker; the token itself is never logged.
/// </summary>
public sealed class PlatformServiceTokenProvider(PlatformEntitlementsOptions options)
{
    public string GetToken()
    {
        if (!string.IsNullOrWhiteSpace(options.ServiceTokenFile))
        {
            try
            {
                return File.ReadAllText(options.ServiceTokenFile).Trim();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return string.Empty;
            }
        }

        return options.ServiceToken.Trim();
    }
}
