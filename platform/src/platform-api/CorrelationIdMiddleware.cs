namespace NexoLaboral.Platform.Api;

/// <summary>
/// Accepts a client-supplied correlation id when it is a safe short token, otherwise generates one.
/// The same value is returned in the response header and used by the append-only audit writer.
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
        string correlationId = context.Request.Headers[HeaderName].ToString().Trim();
        if (!IsValid(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }

        context.Items[ItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;
        await this.next(context);
    }

    public static string Get(HttpContext context) =>
        context.Items[ItemKey] as string
        ?? throw new InvalidOperationException("Correlation id middleware did not run.");

    private static bool IsValid(string value) =>
        value.Length is > 0 and <= 128
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character)
            || character is '-' or '_' or '.' or ':');
}
