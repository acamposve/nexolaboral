namespace NexoLaboral.Platform.Api.Contracts;

/// <summary>
/// Administrative request to provision a platform identity and ensure its tenant membership.
/// </summary>
/// <remarks>
/// A caller selects the tenant either directly (<see cref="TenantId"/>) or through the app mapping
/// (<see cref="AppKey"/> + <see cref="ExternalTenantRef"/>) that links a local company to its
/// platform tenant. Supplying both forms is rejected so the target is never ambiguous.
/// </remarks>
public sealed record ProvisionPlatformUserRequest(
    string? Email,
    string? DisplayName,
    string? TenantId,
    string? AppKey,
    string? ExternalTenantRef,
    string? RoleTemplate);

/// <summary>
/// Result of provisioning. <see cref="TemporaryPassword"/> is present only when the identity was
/// created by this call; it is never returned by lookup and is not stored in the local app.
/// </summary>
public sealed record ProvisionPlatformUserResponse(
    Guid Subject,
    string Email,
    string DisplayName,
    string Status,
    bool Created,
    string? TemporaryPassword,
    Guid TenantId,
    string RoleTemplate,
    IReadOnlyList<string> PlatformRoles);

public sealed record PlatformUserLookupResponse(
    Guid Subject,
    string Email,
    string DisplayName,
    string Status,
    IReadOnlyList<PlatformMembershipView> Memberships,
    IReadOnlyList<string> PlatformRoles);

public sealed record PlatformMembershipView(
    Guid TenantId,
    string RoleTemplate,
    string Status);
