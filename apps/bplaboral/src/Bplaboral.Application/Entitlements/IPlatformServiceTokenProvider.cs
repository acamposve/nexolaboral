using System.Globalization;

namespace Bplaboral.Application.Entitlements;

/// <summary>Resolves the service token for one local tenant; never accepts a client-supplied tenant.</summary>
public interface IPlatformServiceTokenProvider
{
    string? GetToken(long tenantId);
}

/// <summary>
/// Configuration-backed token source. A per-tenant file is re-read on every call (rotation
/// without restart); otherwise the inline per-tenant token is returned. Values are never logged.
/// </summary>
public sealed class ConfiguredPlatformServiceTokenProvider(PlatformEntitlementsOptions options)
    : IPlatformServiceTokenProvider
{
    public string? GetToken(long tenantId)
    {
        if (tenantId <= 0)
        {
            return null;
        }

        string key = tenantId.ToString(CultureInfo.InvariantCulture);
        if (options.TenantServiceTokenFiles.TryGetValue(key, out string? file)
            && !string.IsNullOrWhiteSpace(file))
        {
            try
            {
                string fileToken = File.ReadAllText(file).Trim();
                return string.IsNullOrWhiteSpace(fileToken) ? null : fileToken;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return null;
            }
        }

        if (options.TenantServiceTokens.TryGetValue(key, out string? token)
            && !string.IsNullOrWhiteSpace(token))
        {
            return token.Trim();
        }

        return null;
    }
}