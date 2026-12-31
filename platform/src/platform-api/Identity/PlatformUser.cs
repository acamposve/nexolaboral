using Microsoft.AspNetCore.Identity;

namespace NexoLaboral.Platform.Api.Identity;

public static class PlatformUserStatuses
{
    public const string Active = "active";
    public const string Suspended = "suspended";
    public const string Disabled = "disabled";
}

/// <summary>
/// The Identity user row is the existing <c>platform.users</c> subject row. Extending it keeps the
/// OIDC <c>sub</c> equal to the stable platform user id required by ADR-001.
/// </summary>
public sealed class PlatformUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public string Status { get; set; } = PlatformUserStatuses.Active;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
