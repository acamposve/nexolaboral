namespace Avila.Platform.Entitlements;

/// <summary>
/// Fail-closed validation for the F1 command gate. Enabling the integration requires an http(s)
/// base URL, an app key and a service token source. A disabled integration needs nothing because
/// the gate denies without any HTTP call and existing behaviour is unchanged.
/// </summary>
public static class PlatformEntitlementsPolicy
{
    /// <summary>Returns an error message when the enabled configuration is incomplete; null when valid.</summary>
    public static string? Validate(PlatformEntitlementsOptions platform)
    {
        ArgumentNullException.ThrowIfNull(platform);

        if (!platform.Enabled)
        {
            return null;
        }

        if (!platform.HasValidBaseUrl)
        {
            return "Platform:Entitlements:BaseUrl must be an absolute http or https URL when Platform:Entitlements:Enabled=true.";
        }

        if (string.IsNullOrWhiteSpace(platform.AppKey))
        {
            return "Platform:Entitlements:AppKey is required when Platform:Entitlements:Enabled=true.";
        }

        if (!platform.HasTokenSource)
        {
            return "Platform:Entitlements:ServiceToken or Platform:Entitlements:ServiceTokenFile is required when Platform:Entitlements:Enabled=true.";
        }

        return null;
    }
}
