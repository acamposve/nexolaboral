using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class AdminAuditEndpoints
{
    public static IEndpointRouteBuilder MapAdminAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/v1/admin/changes", ListChangesAsync)
            .RequireAuthorization(PlatformPolicies.AuditRead)
            .RequireRateLimiting(PlatformRateLimiting.AdminPolicy)
            .WithName("AdminListChanges")
            .WithTags("Admin");

        return endpoints;
    }

    private static async Task<IResult> ListChangesAsync(
        Guid? tenantId,
        string? appKey,
        string? correlationId,
        DateTimeOffset? occurredAfter,
        DateTimeOffset? occurredBefore,
        Guid? cursorId,
        int? limit,
        PlatformAuditReader reader,
        ILogger<PlatformAuditReader> logger,
        CancellationToken cancellationToken)
    {
        if (limit is not null && (limit < 1 || limit > 500))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                "limit must be between 1 and 500.",
                "invalid_limit");
        }

        if (occurredAfter is not null
            && occurredBefore is not null
            && occurredAfter >= occurredBefore)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                "occurredAfter must be earlier than occurredBefore.",
                "invalid_audit_window");
        }

        if (cursorId is not null && occurredBefore is null)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                "cursorId requires occurredBefore (the occurred_at of the last row of the previous page).",
                "invalid_audit_cursor");
        }

        string? normalizedAppKey = string.IsNullOrWhiteSpace(appKey) ? null : appKey.Trim();
        string? normalizedCorrelation = string.IsNullOrWhiteSpace(correlationId)
            ? null
            : correlationId.Trim();

        return await AdminEndpointHelpers.ExecuteAsync(
            async () => Results.Ok(await reader.ListAsync(
                tenantId,
                normalizedAppKey,
                normalizedCorrelation,
                occurredAfter,
                occurredBefore,
                cursorId,
                limit ?? 100,
                cancellationToken)),
            logger);
    }
}
