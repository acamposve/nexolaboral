using Avila.Platform.Authorization;
using Avila.Platform.Entitlements;
using Avila.Platform.Identity;
using Avila.Platform.Tenancy;

namespace Avila.Api.Tenancy;

/// <summary>
/// Optional F1 gate for mutating API commands. Disabled by default: with
/// Platform:Entitlements:Enabled=false (the deployed default while no stage token exists) the
/// guard is a no-op and existing behaviour is unchanged. When enabled, every mutating request
/// evaluates the capability mapped from the route before the handler runs and fails closed on
/// denial, kill switch or incomplete configuration.
/// </summary>
public sealed class CommandEntitlementGuardMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ICommandEntitlementGuard _guard;
    private readonly CommandCapabilityMap _capabilities;

    public CommandEntitlementGuardMiddleware(
        RequestDelegate next,
        ICommandEntitlementGuard guard,
        CommandCapabilityMap capabilities)
    {
        _next = next;
        _guard = guard;
        _capabilities = capabilities;
    }

    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext)
    {
        var method = context.Request.Method;
        var isMutation = HttpMethods.IsPost(method)
                         || HttpMethods.IsPut(method)
                         || HttpMethods.IsPatch(method)
                         || HttpMethods.IsDelete(method);

        if (!isMutation
            || !tenantContext.IsResolved
            || context.Items[typeof(SessionPrincipal)] is not SessionPrincipal principal)
        {
            await _next(context);
            return;
        }

        var capability = _capabilities.Resolve(context.Request.Path);
        if (capability is null)
        {
            // No mapped capability: the guard does not expand its scope silently. The command
            // proceeds under the existing authorization rules only.
            await _next(context);
            return;
        }

        var correlationId = context.Request.Headers[RequestObservabilityHeader].FirstOrDefault();
        CommandGuardResult result = await _guard.EvaluateAsync(
            principal.TenantId,
            capability,
            correlationId,
            context.RequestAborted);

        if (result.Allowed)
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new
        {
            error = "PLATFORM_ENTITLEMENT_DENIED",
            capability,
            reason = result.Reason,
            source = result.Source,
            correlationId = result.CorrelationId
        });
    }

    private const string RequestObservabilityHeader = "X-Correlation-ID";
}

/// <summary>
/// Maps mutating route prefixes to avila.* capabilities. Deliberately explicit and small: a
/// route without an entry is not guarded rather than guessed.
/// </summary>
public sealed class CommandCapabilityMap
{
    private readonly IReadOnlyDictionary<string, string> _prefixes;

    public CommandCapabilityMap(IReadOnlyDictionary<string, string> prefixes)
    {
        _prefixes = prefixes;
    }

    public static CommandCapabilityMap Default { get; } = new(
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["/api/v1/sales"] = "avila.sales.command",
            ["/api/v1/purchasing"] = "avila.purchasing.command",
            ["/api/v1/inventory"] = "avila.inventory.command",
            ["/api/v1/billing"] = "avila.billing.command",
            ["/api/v1/accounting"] = "avila.accounting.command",
        });

    public string? Resolve(string path)
    {
        foreach ((string prefix, string capability) in _prefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return capability;
            }
        }

        return null;
    }
}

public static class CommandEntitlementGuardExtensions
{
    public static IApplicationBuilder UseCommandEntitlementGuard(this IApplicationBuilder app)
        => app.UseMiddleware<CommandEntitlementGuardMiddleware>();
}
