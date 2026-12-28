using System.Globalization;

using Microsoft.Extensions.Primitives;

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
        HttpContext httpContext,
        PlatformAuditReader reader,
        ILogger<PlatformAuditReader> logger,
        CancellationToken cancellationToken)
    {
        // Manual query binding: ASP.NET's automatic binding of DateTimeOffset?/Guid? answers
        // duplicated or malformed query keys with an unhandled 500. Binding from the raw query
        // lets this endpoint answer every malformed request with a consistent 400 problem
        // document instead (denegación por defecto: un request malformado nunca es un error del
        // servidor).
        IQueryCollection query = httpContext.Request.Query;

        if (TryGetSingle(query, "tenantId", out string? tenantIdRaw) is { } tenantIdProblem)
        {
            return tenantIdProblem;
        }

        if (TryGetSingle(query, "appKey", out string? appKeyRaw) is { } appKeyProblem)
        {
            return appKeyProblem;
        }

        if (TryGetSingle(query, "correlationId", out string? correlationIdRaw) is { } correlationIdProblem)
        {
            return correlationIdProblem;
        }

        if (TryGetSingle(query, "occurredAfter", out string? occurredAfterRaw) is { } occurredAfterProblem)
        {
            return occurredAfterProblem;
        }

        if (TryGetSingle(query, "occurredBefore", out string? occurredBeforeRaw) is { } occurredBeforeProblem)
        {
            return occurredBeforeProblem;
        }

        if (TryGetSingle(query, "cursorId", out string? cursorIdRaw) is { } cursorIdProblem)
        {
            return cursorIdProblem;
        }

        if (TryGetSingle(query, "limit", out string? limitRaw) is { } limitProblem)
        {
            return limitProblem;
        }

        if (!TryParseOptionalGuid(tenantIdRaw, "tenantId", out Guid? tenantId, out string? parseProblem))
        {
            return InvalidFilter(parseProblem);
        }

        if (!TryParseOptionalDateTimeOffset(occurredAfterRaw, "occurredAfter", out DateTimeOffset? occurredAfter, out parseProblem))
        {
            return InvalidWindow(parseProblem);
        }

        if (!TryParseOptionalDateTimeOffset(occurredBeforeRaw, "occurredBefore", out DateTimeOffset? occurredBefore, out parseProblem))
        {
            return InvalidWindow(parseProblem);
        }

        if (!TryParseOptionalGuid(cursorIdRaw, "cursorId", out Guid? cursorId, out parseProblem))
        {
            return InvalidCursor(parseProblem);
        }

        if (!TryParseOptionalInt(limitRaw, "limit", out int? limit, out parseProblem))
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                parseProblem,
                "invalid_limit");
        }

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

        string? normalizedAppKey = string.IsNullOrWhiteSpace(appKeyRaw) ? null : appKeyRaw.Trim();
        string? normalizedCorrelation = string.IsNullOrWhiteSpace(correlationIdRaw)
            ? null
            : correlationIdRaw.Trim();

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

    private static IResult InvalidFilter(string detail) => ApiProblems.Create(
        StatusCodes.Status400BadRequest,
        "Invalid request",
        detail,
        "invalid_audit_filter");

    private static IResult InvalidWindow(string detail) => ApiProblems.Create(
        StatusCodes.Status400BadRequest,
        "Invalid request",
        detail,
        "invalid_audit_window");

    private static IResult InvalidCursor(string detail) => ApiProblems.Create(
        StatusCodes.Status400BadRequest,
        "Invalid request",
        detail,
        "invalid_audit_cursor");

    /// <summary>
    /// Reads a query parameter that must appear at most once. A duplicated parameter is a
    /// malformed request: 400 with a consistent problem code instead of a binding 500.
    /// </summary>
    private static IResult? TryGetSingle(IQueryCollection query, string key, out string? value)
    {
        value = null;
        if (!query.TryGetValue(key, out StringValues values))
        {
            return null;
        }

        if (values.Count > 1)
        {
            return ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                $"Parameter '{key}' must appear at most once.",
                "invalid_audit_filter");
        }

        value = values[0];
        return null;
    }

    private static bool TryParseOptionalGuid(
        string? raw,
        string parameterName,
        out Guid? parsed,
        out string error)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = string.Empty;
            return true;
        }

        if (Guid.TryParse(raw, out Guid parsedGuid))
        {
            parsed = parsedGuid;
            error = string.Empty;
            return true;
        }

        error = $"Parameter '{parameterName}' is not a valid identifier.";
        return false;
    }

    private static bool TryParseOptionalDateTimeOffset(
        string? raw,
        string parameterName,
        out DateTimeOffset? parsed,
        out string error)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = string.Empty;
            return true;
        }

        if (DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsedValue))
        {
            parsed = parsedValue;
            error = string.Empty;
            return true;
        }

        error = $"Parameter '{parameterName}' is not a valid timestamp (expected ISO 8601).";
        return false;
    }

    private static bool TryParseOptionalInt(
        string? raw,
        string parameterName,
        out int? parsed,
        out string error)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = string.Empty;
            return true;
        }

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInt))
        {
            parsed = parsedInt;
            error = string.Empty;
            return true;
        }

        error = $"Parameter '{parameterName}' is not a valid integer.";
        return false;
    }
}
