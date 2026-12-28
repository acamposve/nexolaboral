using Microsoft.AspNetCore.Mvc;

namespace NexoLaboral.Platform.Api;

/// <summary>
/// Accepts a client-supplied correlation id only when it is a single safe short token. An absent
/// header is generated; a present but invalid value is rejected with 400 instead of being
/// silently replaced. The effective value is returned in the response header and is persisted in
/// audit and idempotency rows.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";
    private const string ItemKey = "NexoLaboral.CorrelationId";
    private readonly RequestDelegate next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        this.next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        Microsoft.Extensions.Primitives.StringValues values =
            context.Request.Headers[HeaderName];

        string correlationId;
        if (values.Count == 0)
        {
            correlationId = Guid.NewGuid().ToString("N");
        }
        else if (values.Count == 1 && IsValid(values[0]))
        {
            correlationId = values[0]!;
        }
        else
        {
            context.Response.Headers[HeaderName] = Guid.NewGuid().ToString("N");
            IResult problem = ApiProblems.Create(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                "X-Correlation-ID must be a single value of 1-128 characters from [A-Za-z0-9._:-].",
                "invalid_correlation_id");
            await problem.ExecuteAsync(context);
            return;
        }

        context.Items[ItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;
        await this.next(context);
    }

    public static string Get(HttpContext context) =>
        context.Items[ItemKey] as string
        ?? throw new InvalidOperationException("Correlation id middleware did not run.");

    private static bool IsValid(string? value) =>
        value is not null
        && value.Length is > 0 and <= 128
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character)
            || character is '-' or '_' or '.' or ':');
}
