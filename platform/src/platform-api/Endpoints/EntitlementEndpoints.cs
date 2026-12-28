using System.Security.Claims;

using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Domain;
using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class EntitlementEndpoints
{
    private const int MaximumCapabilities = 100;
    private const int MaximumCapabilityLength = 200;

    public static IEndpointRouteBuilder MapEntitlementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/v1/entitlements/evaluate", EvaluateAsync)
            .RequireAuthorization(PlatformPolicies.Service)
            .RequireRateLimiting(PlatformRateLimiting.EvaluatePolicy)
            .WithName("EvaluateEntitlements")
            .WithTags("Entitlements");

        return endpoints;
    }

    private static async Task<IResult> EvaluateAsync(
        EvaluateEntitlementsRequest request,
        ClaimsPrincipal user,
        PostgresEntitlementStore store,
        EntitlementEvaluator evaluator,
        TimeProvider timeProvider,
        ILogger<EntitlementEvaluator> logger,
        CancellationToken cancellationToken)
    {
        string? appKey = user.FindFirst(PlatformClaimTypes.AppKey)?.Value;
        string? tenantValue = user.FindFirst(PlatformClaimTypes.TenantId)?.Value;

        if (string.IsNullOrWhiteSpace(appKey)
            || !Guid.TryParse(tenantValue, out Guid tenantId)
            || tenantId == Guid.Empty)
        {
            return ApiProblems.Create(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "The service token does not carry a tenant and app context.",
                "missing_token_claims");
        }

        if (!TryNormalizeCapabilities(request.Capabilities, out string[] capabilities))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                $"capabilities must contain between 1 and {MaximumCapabilities} non-blank keys of at most {MaximumCapabilityLength} characters.",
                "invalid_capabilities");
        }

        DateTimeOffset evaluatedAt = timeProvider.GetUtcNow();

        try
        {
            EvaluationLoadResult load = await store.LoadAsync(
                tenantId,
                appKey,
                capabilities,
                cancellationToken);

            if (load.Status == EvaluationLoadStatus.TenantNotFound)
            {
                return ApiProblems.Create(
                    StatusCodes.Status403Forbidden,
                    "Forbidden",
                    "The token tenant is not available.",
                    "tenant_not_found");
            }

            if (load.Status == EvaluationLoadStatus.AppNotMapped || load.Tenant is null)
            {
                return ApiProblems.Create(
                    StatusCodes.Status403Forbidden,
                    "Forbidden",
                    "The app is not actively mapped to this tenant.",
                    "tenant_app_not_mapped");
            }

            IReadOnlyList<EntitlementDecision> decisions = evaluator.Evaluate(
                load.Tenant,
                load.Facts,
                capabilities,
                evaluatedAt);

            EvaluateEntitlementsResponse response = new(
                tenantId,
                appKey,
                evaluatedAt,
                decisions);

            return Results.Ok(response);
        }
        catch (PlatformDatabaseUnavailableException)
        {
            return ApiProblems.Create(
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                "The platform database is not configured.",
                "database_unavailable");
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            logger.LogError(
                "Transient database failure while evaluating entitlements: {ExceptionType}",
                exception.GetType().Name);

            return ApiProblems.Create(
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                "Entitlement evaluation is temporarily unavailable.",
                "database_unavailable");
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            logger.LogError(
                "Non-transient database failure while evaluating entitlements: {ExceptionType} SQLSTATE {SqlState}",
                exception.GetType().Name,
                DatabaseFailures.SqlState(exception));

            return ApiProblems.Create(
                StatusCodes.Status500InternalServerError,
                "Internal server error",
                "The request could not be processed.",
                "internal_error");
        }
    }

    private static bool TryNormalizeCapabilities(
        IReadOnlyList<string>? rawCapabilities,
        out string[] capabilities)
    {
        capabilities = [];

        if (rawCapabilities is null
            || rawCapabilities.Count == 0
            || rawCapabilities.Count > MaximumCapabilities)
        {
            return false;
        }

        List<string> normalized = new(rawCapabilities.Count);
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string? raw in rawCapabilities)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string capability = raw.Trim();
            if (capability.Length > MaximumCapabilityLength)
            {
                return false;
            }

            if (seen.Add(capability))
            {
                normalized.Add(capability);
            }
        }

        if (normalized.Count == 0)
        {
            return false;
        }

        capabilities = [.. normalized];
        return true;
    }
}
