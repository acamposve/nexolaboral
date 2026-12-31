using Convenciones.Administration;

namespace Convenciones.Api.Infrastructure;

/// <summary>
/// Used when the platform identity admin API URL or operator secret is not configured. Every call
/// fails with a stable code the endpoint maps to 503: retrying will not help, and the screen can say
/// so instead of showing a generic error.
/// </summary>
public sealed class NullAuthAdminClient : IAuthAdminClient
{
    public Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        Guid companyId,
        CancellationToken cancellationToken) => throw NotConfigured();

    public Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken) =>
        throw NotConfigured();

    public Task DeleteAsync(Guid subject, CancellationToken cancellationToken) => throw NotConfigured();

    private static AuthAdminException NotConfigured() =>
        new(
            AuthAdminException.NotConfigured,
            "The platform identity admin API is not configured in this deployment.");
}
