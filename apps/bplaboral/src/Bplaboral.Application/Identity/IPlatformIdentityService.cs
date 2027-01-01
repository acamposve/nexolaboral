using Bplaboral.Domain.Identity;
using Bplaboral.Domain.Tenancy;

namespace Bplaboral.Application.Identity;

public enum PlatformIdentityOutcome
{
    Success = 1,
    NotFound = 2,
    Blocked = 3,
    ReferenceTenantDenied = 4,
    AmbiguousEmail = 5,
    SubjectConflict = 6,
}

public sealed record PlatformIdentityResult(
    PlatformIdentityOutcome Outcome,
    AppUser? User,
    Tenant? Tenant);

/// <summary>
/// Resolves a platform OIDC subject to the local account and tenant used for authorization. The
/// local account remains the authority for tenant, role and status.
/// </summary>
public interface IPlatformIdentityService
{
    Task<PlatformIdentityResult> ResolveAsync(
        string subject,
        string? email,
        bool emailVerified,
        bool linkByEmail,
        CancellationToken cancellationToken = default);
}