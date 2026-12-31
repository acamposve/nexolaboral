using Convenciones.Administration;

namespace Convenciones.Api.Infrastructure;

/// <summary>
/// Used while the platform OIDC provider has no user-provisioning admin API. Every call fails with a
/// stable code the endpoint maps to 503: retrying will not help, and the screen can say so instead of
/// showing a generic error.
/// </summary>
public sealed class NullAuthAdminClient : IAuthAdminClient
{
    public Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        string redirectTo,
        CancellationToken cancellationToken) => throw NotConfigured();

    public Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken) =>
        throw NotConfigured();

    public Task DeleteAsync(Guid subject, CancellationToken cancellationToken) => throw NotConfigured();

    private static AuthAdminException NotConfigured() =>
        new(
            AuthAdminException.NotConfigured,
            "The platform OIDC provider does not expose a user-provisioning API in this deployment.");
}
