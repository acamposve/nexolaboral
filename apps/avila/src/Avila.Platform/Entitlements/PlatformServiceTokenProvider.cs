namespace Avila.Platform.Entitlements;

/// <summary>Resolves the current v1 service token; never logs or persists it.</summary>
public interface IPlatformServiceTokenProvider
{
    string GetToken();
}

/// <summary>
/// Resolves the current v1 service token on every evaluation. A file source lets the platform
/// rotate the token without rebuilding or restarting the process; the token itself is never
/// logged and never leaves the process except in the Authorization header.
/// </summary>
public sealed class PlatformServiceTokenProvider(PlatformEntitlementsOptions options)
    : IPlatformServiceTokenProvider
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
