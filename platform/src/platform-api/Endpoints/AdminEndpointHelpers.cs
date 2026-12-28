using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

internal static class AdminEndpointHelpers
{
    private static readonly Regex IdempotencyKeyPattern =
        new("^[A-Za-z0-9._:-]{1,128}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions IdempotencyJsonOptions =
        new(JsonSerializerDefaults.Web);

    public static string RequireActorSubject(HttpContext context)
    {
        string? subject = context.User.FindFirst(PlatformClaimTypes.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new AdminOperationException(
                StatusCodes.Status403Forbidden,
                "missing_operator_subject",
                "Forbidden",
                "The operator token does not carry a subject.");
        }

        return subject;
    }

    public static string CorrelationId(HttpContext context) =>
        CorrelationIdMiddleware.Get(context);

    public static IdempotencyContext Idempotency(
        HttpContext context,
        string operation,
        string resourceKey,
        object request)
    {
        string key = RequireIdempotencyKey(context);
        string actor = RequireActorSubject(context);
        string correlationId = CorrelationId(context);
        string requestHash = ComputeRequestHash(operation, resourceKey, request);

        return new IdempotencyContext(
            operation,
            resourceKey,
            key,
            requestHash,
            actor,
            correlationId);
    }

    public static IResult IdempotentResponse<T>(
        HttpContext context,
        AdminWriteResult<T> result,
        Func<T, IResult> success)
    {
        if (result.Replayed)
        {
            context.Response.Headers["Idempotency-Replayed"] = "true";
        }

        // On replay this restores the correlation id of the original mutation rather than the
        // correlation of the retry that hit the idempotency record.
        context.Response.Headers[CorrelationIdMiddleware.HeaderName] = result.CorrelationId;
        return success(result.Value);
    }

    private static string RequireIdempotencyKey(HttpContext context)
    {
        Microsoft.Extensions.Primitives.StringValues values =
            context.Request.Headers["Idempotency-Key"];

        if (values.Count == 0)
        {
            throw AdminOperationException.BadRequest(
                "idempotency_key_required",
                "Idempotency-Key is required for administrative mutations.");
        }

        if (values.Count != 1
            || string.IsNullOrEmpty(values[0])
            || !IdempotencyKeyPattern.IsMatch(values[0]!))
        {
            throw AdminOperationException.BadRequest(
                "idempotency_key_invalid",
                "Idempotency-Key must be a single value of 1-128 characters from [A-Za-z0-9._:-].");
        }

        return values[0]!;
    }

    private static string ComputeRequestHash(string operation, string resourceKey, object request)
    {
        string serialized = JsonSerializer.Serialize(request, IdempotencyJsonOptions);
        string canonical = $"{operation}\n{resourceKey}\n{serialized}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task<IResult> ExecuteAsync(
        Func<Task<IResult>> action,
        ILogger logger)
    {
        try
        {
            return await action();
        }
        catch (AdminOperationException exception)
        {
            return ApiProblems.Create(
                exception.StatusCode,
                exception.Title,
                exception.Detail,
                exception.Code);
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            logger.LogError(
                "Transient administrative database failure: {ExceptionType}",
                exception.GetType().Name);

            return ApiProblems.Create(
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                "The administrative database path is temporarily unavailable.",
                "database_unavailable");
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            logger.LogError(
                "Non-transient administrative database failure: {ExceptionType} SQLSTATE {SqlState}",
                exception.GetType().Name,
                DatabaseFailures.SqlState(exception));

            return ApiProblems.Create(
                StatusCodes.Status500InternalServerError,
                "Internal server error",
                "The request could not be processed.",
                "internal_error");
        }
    }
}
