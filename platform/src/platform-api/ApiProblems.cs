using Microsoft.AspNetCore.Mvc;

namespace NexoLaboral.Platform.Api;

public static class ApiProblems
{
    public static IResult Create(int statusCode, string title, string detail, string code)
    {
        ProblemDetails problem = new()
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = $"urn:nexolaboral:problem:{code}",
        };
        problem.Extensions["code"] = code;

        return Results.Json(
            problem,
            contentType: "application/problem+json; charset=utf-8",
            statusCode: statusCode);
    }
}
