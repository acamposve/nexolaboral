namespace Convenciones.Worker.Platform;

/// <summary>
/// Fail-closed validation for the F1 worker gate. Enabling the worker requires the same explicit
/// single-company scope the platform maps 1:1 to its tenant, plus a configured platform endpoint,
/// capability and token source. A disabled worker does not need them because it never claims runs.
/// </summary>
public static class PlatformEntitlementsPolicy
{
    public static string? Validate(PlatformEntitlementsOptions platform, WorkerOptions worker)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(worker);

        if (!worker.Enabled)
        {
            return null;
        }

        if (!worker.RequireScope)
        {
            return "Worker:RequireScope=true is required when the F1 platform entitlement gate is active.";
        }

        if (worker.AllowedCompanyId is null)
        {
            return "Worker:AllowedCompanyId is required for the 1:1 platform tenant-company mapping.";
        }

        if (worker.AuthorizedCompanyId is null)
        {
            return "Worker:AuthorizedCompanyId is required for the 1:1 platform tenant-company mapping.";
        }

        if (worker.AllowedCompanyId != worker.AuthorizedCompanyId)
        {
            return "Worker:AllowedCompanyId must match Worker:AuthorizedCompanyId (one company per tenant).";
        }

        if (string.IsNullOrWhiteSpace(platform.BaseUrl))
        {
            return "Platform:Entitlements:BaseUrl is required when Worker:Enabled=true.";
        }

        if (!platform.HasValidBaseUrl)
        {
            return "Platform:Entitlements:BaseUrl must be an absolute http or https URL.";
        }

        if (string.IsNullOrWhiteSpace(platform.WorkerCapability))
        {
            return "Platform:Entitlements:WorkerCapability is required when Worker:Enabled=true.";
        }

        if (!platform.HasTokenSource)
        {
            return "Platform:Entitlements:ServiceToken or Platform:Entitlements:ServiceTokenFile is required when Worker:Enabled=true.";
        }

        return null;
    }
}
