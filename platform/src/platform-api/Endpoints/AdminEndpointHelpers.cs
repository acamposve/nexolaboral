using System.Security.Claims;

using Npgsql;

using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

internal static class AdminEndpointHelpers
{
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
        catch (Exception exception) when (
            exception is PlatformDatabaseUnavailableException
                or NpgsqlException
                or TimeoutException)
        {
            logger.LogError(
                "Administrative operation failed: {ExceptionType}",
                exception.GetType().Name);

            return ApiProblems.Create(
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                "The administrative database path is temporarily unavailable.",
                "database_unavailable");
        }
    }
}
