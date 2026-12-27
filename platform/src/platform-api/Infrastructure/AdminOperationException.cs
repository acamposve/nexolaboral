namespace NexoLaboral.Platform.Api.Infrastructure;

public sealed class AdminOperationException : Exception
{
    public AdminOperationException(int statusCode, string code, string title, string detail)
        : base(detail)
    {
        this.StatusCode = statusCode;
        this.Code = code;
        this.Title = title;
        this.Detail = detail;
    }

    public int StatusCode { get; }

    public string Code { get; }

    public string Title { get; }

    public string Detail { get; }

    public static AdminOperationException BadRequest(string code, string detail) =>
        new(StatusCodes.Status400BadRequest, code, "Invalid request", detail);

    public static AdminOperationException NotFound(string code, string detail) =>
        new(StatusCodes.Status404NotFound, code, "Not found", detail);

    public static AdminOperationException Conflict(string code, string detail) =>
        new(StatusCodes.Status409Conflict, code, "Conflict", detail);
}
