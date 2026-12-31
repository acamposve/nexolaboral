using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Identity;
using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

/// <summary>
/// OIDC identity provisioning. It uses the existing operator-token <c>platform.admin</c> policy, and
/// a created user whose membership role template is <c>platform_admin</c> or <c>platform_auditor</c>
/// receives that ASP.NET Core Identity role for subsequent OIDC tokens.
/// </summary>
/// <remarks>
/// The POST is idempotent by email: a retry with the same address reuses the existing subject and
/// never resets its password. Because a new identity returns a one-time temporary credential, the
/// endpoint does not replay a previous response through the control-plane idempotency store.
/// </remarks>
public static class AdminUserEndpoints
{
    public static IEndpointRouteBuilder MapAdminUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder admin = endpoints
            .MapGroup("/v1/admin")
            .RequireAuthorization(PlatformPolicies.Admin)
            .RequireRateLimiting(PlatformRateLimiting.AdminPolicy)
            .WithTags("Admin");

        admin.MapPost("/users", ProvisionUserAsync)
            .WithName("AdminProvisionUser");

        admin.MapGet("/users/by-email", FindUserByEmailAsync)
            .WithName("AdminFindUserByEmail");

        admin.MapDelete("/users/{subject:guid}", DeleteUserAsync)
            .WithName("AdminDeleteUser");

        return endpoints;
    }

    private static Task<IResult> ProvisionUserAsync(
        ProvisionPlatformUserRequest request,
        PlatformUserProvisioner provisioner,
        ILogger<PlatformUserProvisioner> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                ProvisionPlatformUserResponse result = await provisioner
                    .ProvisionAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                return result.Created
                    ? Results.Created($"/v1/admin/users/{result.Subject}", result)
                    : Results.Ok(result);
            },
            logger);

    private static Task<IResult> FindUserByEmailAsync(
        HttpContext httpContext,
        PlatformUserProvisioner provisioner,
        ILogger<PlatformUserProvisioner> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                PlatformUserLookupResponse? user = await provisioner
                    .FindByEmailAsync(httpContext.Request.Query["email"].ToString(), cancellationToken)
                    .ConfigureAwait(false);

                return user is null
                    ? throw AdminOperationException.NotFound(
                        "user_not_found",
                        "No platform user exists with that email.")
                    : Results.Ok(user);
            },
            logger);

    private static Task<IResult> DeleteUserAsync(
        Guid subject,
        PlatformUserProvisioner provisioner,
        ILogger<PlatformUserProvisioner> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                await provisioner.DeleteAsync(subject, cancellationToken).ConfigureAwait(false);
                return Results.NoContent();
            },
            logger);
}
