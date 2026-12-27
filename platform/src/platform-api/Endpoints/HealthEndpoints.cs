using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Infrastructure;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health", () => Results.Ok(
                new HealthResponse("ok", "nexolaboral-platform-api")))
            .AllowAnonymous()
            .WithName("Health");

        endpoints.MapGet("/health/live", () => Results.Ok(
                new HealthResponse("ok", "nexolaboral-platform-api")))
            .AllowAnonymous()
            .WithName("HealthLive");

        endpoints.MapGet("/health/ready", async (
                PlatformDatabase database,
                CancellationToken cancellationToken) =>
            {
                PlatformDatabaseReadiness readiness =
                    await database.CheckReadinessAsync(cancellationToken);

                ReadinessResponse response = new(
                    Status: readiness.DatabaseAvailable && readiness.SchemaReady ? "ready" : "not_ready",
                    DatabaseAvailable: readiness.DatabaseAvailable,
                    SchemaReady: readiness.SchemaReady,
                    Service: "nexolaboral-platform-api");

                return readiness.DatabaseAvailable && readiness.SchemaReady
                    ? Results.Ok(response)
                    : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .AllowAnonymous()
            .WithName("HealthReady");

        return endpoints;
    }
}
