using System.Net.Mail;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Identity;

using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Infrastructure;

using Npgsql;

namespace NexoLaboral.Platform.Api.Identity;

/// <summary>
/// Administrative provisioning for the OIDC identity provider (H-1). It creates the ASP.NET Core
/// Identity user, assigns a platform role when the membership is a platform role, and ensures the
/// <c>platform.memberships</c> row that supplies the OIDC <c>tenant_id</c> claim.
/// </summary>
/// <remarks>
/// A new user receives a generated temporary password returned once. A repeated request for an
/// existing address is idempotent for identity and membership purposes: it reuses the subject and
/// never resets the password or changes the platform roles/membership role of an existing account.
/// The caller is the existing operator-token admin API; the identity role
/// <c>platform_admin</c> is what grants the OIDC <c>platform.admin</c> scope to that user.
/// </remarks>
public sealed class PlatformUserProvisioner(
    UserManager<PlatformUser> userManager,
    PlatformDatabases databases)
{
    private const int MaximumEmailLength = 256;
    private const int MaximumDisplayNameLength = 200;
    private const int MaximumRoleTemplateLength = 64;

    private static readonly Regex RoleTemplatePattern =
        new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AppKeyPattern =
        new("^[a-z][a-z0-9_-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> PlatformRoleTemplates =
        new(StringComparer.Ordinal)
        {
            PlatformIdentityRoles.Administrator,
            PlatformIdentityRoles.Auditor,
        };

    public async Task<ProvisionPlatformUserResponse> ProvisionAsync(
        ProvisionPlatformUserRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string email = NormalizeEmail(request.Email);
        string displayName = NormalizeDisplayName(request.DisplayName);
        string roleTemplate = NormalizeRoleTemplate(request.RoleTemplate);
        Guid tenantId = await this.ResolveTenantAsync(request, cancellationToken).ConfigureAwait(false);

        PlatformUser? user = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
        bool created = false;
        string? temporaryPassword = null;

        if (user is null)
        {
            temporaryPassword = TemporaryPasswordGenerator.Generate();
            user = new PlatformUser
            {
                UserName = email,
                Email = email,
                DisplayName = displayName,
                EmailConfirmed = true,
                LockoutEnabled = true,
                Status = PlatformUserStatuses.Active,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            IdentityResult creation = await userManager.CreateAsync(user, temporaryPassword).ConfigureAwait(false);
            if (!creation.Succeeded)
            {
                // A concurrent request may have created the same address after our lookup. Treat
                // that as the existing-user path rather than failing the retry.
                PlatformUser? concurrent = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
                if (concurrent is null)
                {
                    throw AdminOperationException.BadRequest(
                        "user_creation_failed",
                        "The identity could not be created with the supplied email and display name.");
                }

                user = concurrent;
                temporaryPassword = null;
            }
            else
            {
                created = true;
            }
        }

        if (user.Status != PlatformUserStatuses.Active)
        {
            throw AdminOperationException.Conflict(
                "user_inactive",
                "The platform user is not active and cannot be provisioned.");
        }

        if (created && PlatformRoleTemplates.Contains(roleTemplate))
        {
            IdentityResult role = await userManager.AddToRoleAsync(user, roleTemplate).ConfigureAwait(false);
            if (!role.Succeeded)
            {
                await userManager.DeleteAsync(user).ConfigureAwait(false);
                throw new AdminOperationException(
                    StatusCodes.Status500InternalServerError,
                    "user_role_assignment_failed",
                    "Internal server error",
                    "The identity could not be assigned its platform role.");
            }
        }

        string membershipRole;
        try
        {
            membershipRole = await this.EnsureMembershipAsync(
                user.Id,
                tenantId,
                roleTemplate,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (created)
            {
                await userManager.DeleteAsync(user).ConfigureAwait(false);
            }

            throw;
        }

        IList<string> roles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        return new ProvisionPlatformUserResponse(
            user.Id,
            user.Email ?? email,
            user.DisplayName,
            user.Status,
            created,
            temporaryPassword,
            tenantId,
            membershipRole,
            roles.OrderBy(role => role, StringComparer.Ordinal).ToList());
    }

    public async Task<PlatformUserLookupResponse?> FindByEmailAsync(
        string? email,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw AdminOperationException.BadRequest("email_required", "email is required.");
        }

        string normalized = NormalizeEmail(email);
        PlatformUser? user = await userManager.FindByEmailAsync(normalized).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        IList<string> roles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        IReadOnlyList<PlatformMembershipView> memberships =
            await this.ReadMembershipsAsync(user.Id, cancellationToken).ConfigureAwait(false);

        return new PlatformUserLookupResponse(
            user.Id,
            user.Email ?? normalized,
            user.DisplayName,
            user.Status,
            memberships,
            roles.OrderBy(role => role, StringComparer.Ordinal).ToList());
    }

    public async Task DeleteAsync(Guid subject, CancellationToken cancellationToken)
    {
        PlatformUser? user = await userManager.FindByIdAsync(subject.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return;
        }

        await using (NpgsqlConnection connection =
            await databases.Admin.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        {
            await using NpgsqlCommand command = new(
                "DELETE FROM platform.memberships WHERE user_id = @user_id",
                connection);
            command.Parameters.AddWithValue("user_id", subject);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        IdentityResult deleted = await userManager.DeleteAsync(user).ConfigureAwait(false);
        if (!deleted.Succeeded)
        {
            throw new AdminOperationException(
                StatusCodes.Status500InternalServerError,
                "user_delete_failed",
                "Internal server error",
                "The identity could not be deleted.");
        }
    }

    private async Task<Guid> ResolveTenantAsync(
        ProvisionPlatformUserRequest request,
        CancellationToken cancellationToken)
    {
        bool hasDirectTenant = !string.IsNullOrWhiteSpace(request.TenantId);
        bool hasAppMapping = !string.IsNullOrWhiteSpace(request.AppKey)
            || !string.IsNullOrWhiteSpace(request.ExternalTenantRef);

        if (hasDirectTenant && hasAppMapping)
        {
            throw AdminOperationException.BadRequest(
                "tenant_ambiguous",
                "Use tenantId or appKey + externalTenantRef, not both.");
        }

        if (!hasDirectTenant && !hasAppMapping)
        {
            throw AdminOperationException.BadRequest(
                "tenant_required",
                "tenantId or appKey + externalTenantRef is required.");
        }

        await using NpgsqlConnection connection =
            await databases.Admin.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        if (hasDirectTenant)
        {
            if (!Guid.TryParse(request.TenantId, out Guid tenantId))
            {
                throw AdminOperationException.BadRequest("tenant_id_invalid", "tenantId must be a UUID.");
            }

            await using NpgsqlCommand tenantCommand = new(
                "SELECT status FROM platform.tenants WHERE id = @tenant_id",
                connection);
            tenantCommand.Parameters.AddWithValue("tenant_id", tenantId);
            object? status = await tenantCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (status is null)
            {
                throw AdminOperationException.NotFound("tenant_not_found", "The platform tenant does not exist.");
            }

            if (!string.Equals(status as string, "active", StringComparison.Ordinal))
            {
                throw AdminOperationException.Conflict(
                    "tenant_inactive",
                    "The platform tenant is not active.");
            }

            return tenantId;
        }

        string appKey = request.AppKey?.Trim() ?? string.Empty;
        string externalTenantRef = request.ExternalTenantRef?.Trim() ?? string.Empty;
        if (appKey.Length == 0 || appKey.Length > 100 || !AppKeyPattern.IsMatch(appKey))
        {
            throw AdminOperationException.BadRequest("app_key_invalid", "appKey has an invalid format.");
        }

        if (externalTenantRef.Length == 0 || externalTenantRef.Length > 200)
        {
            throw AdminOperationException.BadRequest(
                "external_tenant_ref_invalid",
                "externalTenantRef must be between 1 and 200 characters.");
        }

        await using NpgsqlCommand mappingCommand = new(
            """
            SELECT ta.tenant_id
            FROM platform.tenant_apps ta
            JOIN platform.apps app ON app.id = ta.app_id
            JOIN platform.tenants tenant ON tenant.id = ta.tenant_id
            WHERE app.key = @app_key
              AND ta.external_tenant_ref = @external_tenant_ref
              AND ta.status = 'active'
              AND app.status = 'active'
              AND tenant.status = 'active'
            """,
            connection);
        mappingCommand.Parameters.AddWithValue("app_key", appKey);
        mappingCommand.Parameters.AddWithValue("external_tenant_ref", externalTenantRef);
        object? mapped = await mappingCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (mapped is not Guid mappedTenantId)
        {
            throw AdminOperationException.NotFound(
                "tenant_not_mapped",
                "No active platform tenant mapping exists for the supplied appKey and externalTenantRef.");
        }

        return mappedTenantId;
    }

    private async Task<string> EnsureMembershipAsync(
        Guid userId,
        Guid tenantId,
        string roleTemplate,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await databases.Admin.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction =
            await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (NpgsqlCommand insert = new(
            """
            INSERT INTO platform.memberships (user_id, tenant_id, role_template, status)
            VALUES (@user_id, @tenant_id, @role_template, 'active')
            ON CONFLICT (user_id, tenant_id) DO NOTHING
            """,
            connection,
            transaction))
        {
            insert.Parameters.AddWithValue("user_id", userId);
            insert.Parameters.AddWithValue("tenant_id", tenantId);
            insert.Parameters.AddWithValue("role_template", roleTemplate);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        string existingRole;
        string existingStatus;
        await using (NpgsqlCommand select = new(
            """
            SELECT role_template, status
            FROM platform.memberships
            WHERE user_id = @user_id AND tenant_id = @tenant_id
            """,
            connection,
            transaction))
        {
            select.Parameters.AddWithValue("user_id", userId);
            select.Parameters.AddWithValue("tenant_id", tenantId);
            await using NpgsqlDataReader reader =
                await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new AdminOperationException(
                    StatusCodes.Status500InternalServerError,
                    "membership_provisioning_failed",
                    "Internal server error",
                    "The platform membership could not be provisioned.");
            }

            existingRole = reader.GetString(0);
            existingStatus = reader.GetString(1);
        }

        if (!string.Equals(existingStatus, "active", StringComparison.Ordinal))
        {
            throw AdminOperationException.Conflict(
                "membership_inactive",
                "The platform membership is not active.");
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return existingRole;
    }

    private async Task<IReadOnlyList<PlatformMembershipView>> ReadMembershipsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await databases.Admin.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlCommand command = new(
            """
            SELECT tenant_id, role_template, status
            FROM platform.memberships
            WHERE user_id = @user_id
            ORDER BY tenant_id
            """,
            connection);
        command.Parameters.AddWithValue("user_id", userId);

        List<PlatformMembershipView> memberships = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            memberships.Add(new PlatformMembershipView(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2)));
        }

        return memberships;
    }

    private static string NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw AdminOperationException.BadRequest("email_required", "email is required.");
        }

        string normalized = email.Trim();
        if (normalized.Length > MaximumEmailLength || !MailAddress.TryCreate(normalized, out _))
        {
            throw AdminOperationException.BadRequest("email_invalid", "email has an invalid format.");
        }

        return normalized;
    }

    private static string NormalizeDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw AdminOperationException.BadRequest("display_name_required", "displayName is required.");
        }

        string normalized = displayName.Trim();
        if (normalized.Length > MaximumDisplayNameLength)
        {
            throw AdminOperationException.BadRequest(
                "display_name_invalid",
                $"displayName must be at most {MaximumDisplayNameLength} characters.");
        }

        return normalized;
    }

    private static string NormalizeRoleTemplate(string? roleTemplate)
    {
        if (string.IsNullOrWhiteSpace(roleTemplate))
        {
            return "member";
        }

        string normalized = roleTemplate.Trim();
        if (normalized.Length > MaximumRoleTemplateLength || !RoleTemplatePattern.IsMatch(normalized))
        {
            throw AdminOperationException.BadRequest(
                "role_template_invalid",
                "roleTemplate must match ^[a-z][a-z0-9_]*$.");
        }

        return normalized;
    }
}
