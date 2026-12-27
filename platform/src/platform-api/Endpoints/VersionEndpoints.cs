using NexoLaboral.Platform.Api.Contracts;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class VersionEndpoints
{
    public static IEndpointRouteBuilder MapVersionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/version", (BuildInfo build) => Results.Ok(
                new VersionResponse(
                    Service: build.Service,
                    Version: build.Version,
                    Commit: build.Commit,
                    Environment: build.Environment)))
            .AllowAnonymous()
            .WithName("Version");

        return endpoints;
    }
}
