using System.Security.Claims;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

using Npgsql;

using OpenIddict.Abstractions;

using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NexoLaboral.Platform.Api.Identity;

public static class PlatformIdentityRoles
{
    public const string Administrator = "platform_admin";
    public const string Auditor = "platform_auditor";
}

/// <summary>
/// Builds the claims principal OpenIddict turns into access, identity and refresh tokens. Tenant
/// membership is read from the platform control plane with the administrative role; the client
/// never supplies it.
/// </summary>
public sealed class OidcClaimsService(
    UserManager<PlatformUser> userManager,
    PlatformDatabases databases,
    IOptions<OidcOptions> options)
{
    public async Task<ClaimsPrincipal> CreatePrincipalAsync(
        PlatformUser user,
        IEnumerable<string> requestedScopes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(requestedScopes);

        IList<string> roles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        IReadOnlyList<Guid> tenantIds = await this.GetActiveTenantIdsAsync(user.Id, cancellationToken)
            .ConfigureAwait(false);

        ClaimsIdentity identity = new(
            authenticationType: TokenValidationParameters.DefaultAuthenticationType,
            nameType: Claims.Name,
            roleType: Claims.Role);

        identity.AddClaim(new Claim(Claims.Subject, user.Id.ToString()));
        identity.AddClaim(new Claim(Claims.Email, user.Email ?? user.UserName ?? user.Id.ToString()));
        identity.AddClaim(new Claim(
            Claims.EmailVerified,
            user.EmailConfirmed ? "true" : "false",
            ClaimValueTypes.Boolean));
        identity.AddClaim(new Claim(Claims.Name, user.DisplayName));

        foreach (string role in roles)
        {
            identity.AddClaim(new Claim(Claims.Role, role));
        }

        foreach (Guid tenantId in tenantIds)
        {
            identity.AddClaim(new Claim("tenant_id", tenantId.ToString()));
        }

        ClaimsPrincipal principal = new(identity);
        principal.SetScopes(FilterScopes(requestedScopes, roles));
        principal.SetAudiences(options.Value.Audience);
        principal.SetDestinations(GetDestinations);

        return principal;
    }

    private static IEnumerable<string> FilterScopes(IEnumerable<string> requestedScopes, IList<string> roles)
    {
        bool isAdministrator = roles.Contains(PlatformIdentityRoles.Administrator, StringComparer.Ordinal);
        bool canAudit = isAdministrator
            || roles.Contains(PlatformIdentityRoles.Auditor, StringComparer.Ordinal);

        foreach (string scope in requestedScopes)
        {
            if (scope == PlatformScopes.Admin && !isAdministrator)
            {
                continue;
            }

            if (scope == PlatformScopes.AuditRead && !canAudit)
            {
                continue;
            }

            yield return scope;
        }
    }

    private async Task<IReadOnlyList<Guid>> GetActiveTenantIdsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await databases.Admin.OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using NpgsqlCommand command = new(
            """
            select tenant_id
            from platform.memberships
            where user_id = @user_id
              and status = 'active'
            order by tenant_id
            """,
            connection);
        command.Parameters.AddWithValue("user_id", userId);

        List<Guid> tenantIds = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tenantIds.Add(reader.GetGuid(0));
        }

        return tenantIds;
    }

    private static IEnumerable<string> GetDestinations(Claim claim) =>
        claim.Type is Claims.Subject
            or Claims.Email
            or Claims.EmailVerified
            or Claims.Name
            or Claims.Role
            or "tenant_id"
            ? [Destinations.AccessToken, Destinations.IdentityToken]
            : [Destinations.AccessToken];
}
