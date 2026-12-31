namespace Convenciones.Administration;

/// <summary>
/// The identity provider's user-provisioning API, as the invitation path needs it (#146a, ADR-030).
/// </summary>
/// <remarks>
/// The interface lives here, in the application module, and the HTTP implementation uses the
/// platform admin API: the orchestration below is testable with a stub, and the privileged operator
/// secret stays in the API process. The platform OIDC provider generates a temporary initial
/// password for a new identity and returns it once; an existing identity is reused without resetting
/// its password. If the admin service is not configured the deployment uses
/// <c>NullAuthAdminClient</c> and the endpoint fails closed.
/// </remarks>
public interface IAuthAdminClient
{
    /// <summary>
    /// Provisions an identity in the caller's company tenant, creating it if needed. The returned
    /// temporary password exists only when this call created the identity.
    /// </summary>
    /// <exception cref="AuthAdminException">
    /// With <c>email_exists</c> when the identity already exists, or <c>provider_unavailable</c> when the
    /// provider fails, so the caller can tell "reuse it" from "retry later".
    /// </exception>
    Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        Guid companyId,
        CancellationToken cancellationToken);

    /// <summary>The subject of an existing identity, or null when there is none.</summary>
    Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Deletes an identity. Used only to compensate a failed provisioning.</summary>
    Task DeleteAsync(Guid subject, CancellationToken cancellationToken);
}

/// <summary>
/// What the provider returned for an invitation: the subject, whether this call created it, and the
/// one-time temporary credential when it did.
/// </summary>
public sealed record AuthInvitation(
    Guid Subject,
    bool Created = true,
    string? TemporaryPassword = null);

/// <summary>
/// A failure of the identity provider, carrying a stable code rather than a provider message.
/// </summary>
public sealed class AuthAdminException : Exception
{
    public const string EmailExists = "email_exists";
    public const string ProviderUnavailable = "provider_unavailable";
    public const string NotConfigured = "not_configured";

    public AuthAdminException(string code, string message, Exception? innerException = null)
        : base(message, innerException) => Code = code;

    /// <summary>One of the constants above. Never a provider-specific string.</summary>
    public string Code { get; }
}
