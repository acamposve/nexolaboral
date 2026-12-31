using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Identity;

using Npgsql;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UserProvisioningIntegrationTests(PlatformApiFixture fixture)
{
    [SkippableFact]
    public async Task Provisioning_creates_identity_membership_and_platform_admin_role()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        string displayName = "Provisioned Operator";
        Guid tenantId = Guid.Parse(PlatformApiFixture.TestTenantId);
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        Guid? subject = null;

        try
        {
            using HttpResponseMessage response = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName,
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = PlatformIdentityRoles.Administrator,
                });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            ProvisionPlatformUserResponse provisioned =
                (await response.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;

            Assert.True(provisioned.Created);
            Assert.False(string.IsNullOrWhiteSpace(provisioned.TemporaryPassword));
            Assert.Equal(tenantId, provisioned.TenantId);
            Assert.Equal(PlatformIdentityRoles.Administrator, provisioned.RoleTemplate);
            Assert.Contains(PlatformIdentityRoles.Administrator, provisioned.PlatformRoles);

            using var factory = fixture.CreateFactoryWithOverrides(new Dictionary<string, string?>());
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            UserManager<PlatformUser> userManager =
                scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();

            PlatformUser? user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.True(user!.EmailConfirmed);
            Assert.Equal(PlatformUserStatuses.Active, user.Status);
            Assert.True(await userManager.CheckPasswordAsync(user, provisioned.TemporaryPassword!));
            Assert.Contains(
                PlatformIdentityRoles.Administrator,
                await userManager.GetRolesAsync(user));

            (string Role, string Status)? membership = await ReadMembershipAsync(subject.Value, tenantId);
            Assert.NotNull(membership);
            Assert.Equal(PlatformIdentityRoles.Administrator, membership!.Value.Role);
            Assert.Equal("active", membership.Value.Status);
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    [SkippableFact]
    public async Task Provisioning_resolves_the_app_tenant_mapping_and_reuses_existing_identity()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        Guid tenantId = Guid.Parse(PlatformApiFixture.TestTenantId);
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        Guid? subject = null;

        try
        {
            using HttpResponseMessage first = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Mapped Member",
                    appKey = "avila",
                    externalTenantRef = "stage-avila-a",
                    roleTemplate = "member",
                });

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            ProvisionPlatformUserResponse provisioned =
                (await first.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;

            Assert.True(provisioned.Created);
            Assert.Equal(tenantId, provisioned.TenantId);
            Assert.Empty(provisioned.PlatformRoles);

            using HttpResponseMessage lookupResponse = await admin.GetAsync(
                $"/v1/admin/users/by-email?email={Uri.EscapeDataString(email)}");
            Assert.Equal(HttpStatusCode.OK, lookupResponse.StatusCode);
            PlatformUserLookupResponse lookup =
                (await lookupResponse.Content.ReadFromJsonAsync<PlatformUserLookupResponse>())!;
            Assert.Equal(provisioned.Subject, lookup.Subject);
            Assert.Contains(
                lookup.Memberships,
                membership => membership.TenantId == tenantId
                    && membership.RoleTemplate == "member"
                    && membership.Status == "active");

            using var factory = fixture.CreateFactoryWithOverrides(new Dictionary<string, string?>());
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            UserManager<PlatformUser> userManager =
                scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();

            using HttpResponseMessage second = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Ignored On Reuse",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = PlatformIdentityRoles.Administrator,
                });

            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            ProvisionPlatformUserResponse reused =
                (await second.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            Assert.False(reused.Created);
            Assert.Null(reused.TemporaryPassword);
            Assert.Equal(provisioned.Subject, reused.Subject);
            Assert.Equal("member", reused.RoleTemplate);
            Assert.Empty(reused.PlatformRoles);

            PlatformUser? user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.True(await userManager.CheckPasswordAsync(user!, provisioned.TemporaryPassword!));
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    [SkippableFact]
    public async Task Provisioning_requires_platform_admin_scope()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        using HttpClient audit = fixture.CreateClient(fixture.CreateOperatorToken("platform.audit.read"));
        using HttpClient service = fixture.CreateClient(fixture.CreateServiceToken());
        using HttpClient anonymous = fixture.CreateAnonymousClient();
        Guid? subject = null;

        try
        {
            using HttpResponseMessage deniedAudit = await PostUserAsync(
                audit,
                new { email, displayName = "Denied Audit", tenantId = PlatformApiFixture.TestTenantId });
            using HttpResponseMessage deniedService = await PostUserAsync(
                service,
                new { email, displayName = "Denied Service", tenantId = PlatformApiFixture.TestTenantId });
            using HttpResponseMessage deniedAnonymous = await PostUserAsync(
                anonymous,
                new { email, displayName = "Denied Anonymous", tenantId = PlatformApiFixture.TestTenantId });

            Assert.Equal(HttpStatusCode.Forbidden, deniedAudit.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, deniedService.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, deniedAnonymous.StatusCode);

            using HttpResponseMessage allowed = await PostUserAsync(
                admin,
                new { email, displayName = "Allowed Admin", tenantId = PlatformApiFixture.TestTenantId });
            Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);

            ProvisionPlatformUserResponse provisioned =
                (await allowed.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    [SkippableFact]
    public async Task Deleting_a_provisioned_user_removes_the_identity_and_membership()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        Guid tenantId = Guid.Parse(PlatformApiFixture.TestTenantId);
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        Guid? subject = null;

        try
        {
            using HttpResponseMessage response = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Deleted Member",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = "member",
                });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            ProvisionPlatformUserResponse provisioned =
                (await response.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;

            using HttpResponseMessage deleted = await admin.DeleteAsync(
                $"/v1/admin/users/{provisioned.Subject}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

            using HttpResponseMessage lookup = await admin.GetAsync(
                $"/v1/admin/users/by-email?email={Uri.EscapeDataString(email)}");
            Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
            Assert.Null(await ReadMembershipAsync(provisioned.Subject, tenantId));

            using var factory = fixture.CreateFactoryWithOverrides(new Dictionary<string, string?>());
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            UserManager<PlatformUser> userManager =
                scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
            Assert.Null(await userManager.FindByIdAsync(provisioned.Subject.ToString()));
            subject = null;
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    [SkippableFact]
    public async Task Provisioning_rejects_an_unmapped_tenant()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        string externalRef = $"unmapped-{Guid.NewGuid():N}";

        using HttpResponseMessage response = await PostUserAsync(
            admin,
            new
            {
                email = UniqueEmail(),
                displayName = "Unmapped User",
                appKey = "convenciones",
                externalTenantRef = externalRef,
                roleTemplate = "member",
            });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("tenant_not_mapped", await ReadProblemCodeAsync(response));
    }

    [SkippableFact]
    public async Task Provisioning_rejects_an_invalid_role_template()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage response = await PostUserAsync(
            admin,
            new
            {
                email = UniqueEmail(),
                displayName = "Invalid Role",
                tenantId = PlatformApiFixture.TestTenantId,
                roleTemplate = "not-a-role",
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("role_template_invalid", await ReadProblemCodeAsync(response));
    }

    [SkippableFact]
    public async Task Provisioning_rejects_an_inactive_user()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        Guid? subject = null;

        try
        {
            using HttpResponseMessage created = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Disabled User",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = "member",
                });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            ProvisionPlatformUserResponse provisioned =
                (await created.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;

            await using (NpgsqlConnection connection = new(fixture.MigratorConnection))
            {
                await connection.OpenAsync();
                await using NpgsqlCommand command = new(
                    "UPDATE platform.users SET status = 'disabled' WHERE id = @user_id",
                    connection);
                command.Parameters.AddWithValue("user_id", provisioned.Subject);
                Assert.Equal(1, await command.ExecuteNonQueryAsync());
            }

            using HttpResponseMessage repeated = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Disabled User",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = "member",
                });

            Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
            Assert.Equal("user_inactive", await ReadProblemCodeAsync(repeated));
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    [SkippableFact]
    public async Task Provisioning_rejects_an_inactive_membership()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        string email = UniqueEmail();
        Guid tenantId = Guid.Parse(PlatformApiFixture.TestTenantId);
        using HttpClient admin = fixture.CreateClient(fixture.CreateOperatorToken("platform.admin"));
        Guid? subject = null;

        try
        {
            using HttpResponseMessage created = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Inactive Membership",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = "member",
                });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            ProvisionPlatformUserResponse provisioned =
                (await created.Content.ReadFromJsonAsync<ProvisionPlatformUserResponse>())!;
            subject = provisioned.Subject;

            await using (NpgsqlConnection connection = new(fixture.MigratorConnection))
            {
                await connection.OpenAsync();
                await using NpgsqlCommand command = new(
                    "UPDATE platform.memberships SET status = 'suspended' "
                    + "WHERE user_id = @user_id AND tenant_id = @tenant_id",
                    connection);
                command.Parameters.AddWithValue("user_id", provisioned.Subject);
                command.Parameters.AddWithValue("tenant_id", tenantId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync());
            }

            using HttpResponseMessage repeated = await PostUserAsync(
                admin,
                new
                {
                    email,
                    displayName = "Inactive Membership",
                    tenantId = PlatformApiFixture.TestTenantId,
                    roleTemplate = "member",
                });

            Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
            Assert.Equal("membership_inactive", await ReadProblemCodeAsync(repeated));
        }
        finally
        {
            if (subject is { } id)
            {
                await DeleteUserAsync(admin, id);
            }
        }
    }

    private static string UniqueEmail() =>
        $"provisioned-{Guid.NewGuid():N}@example.test";

    private static Task<HttpResponseMessage> PostUserAsync(HttpClient client, object request) =>
        client.PostAsJsonAsync(new Uri("/v1/admin/users", UriKind.Relative), request);

    private static async Task DeleteUserAsync(HttpClient client, Guid subject)
    {
        using HttpResponseMessage response = await client.DeleteAsync($"/v1/admin/users/{subject}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private async Task<(string Role, string Status)?> ReadMembershipAsync(Guid userId, Guid tenantId)
    {
        await using NpgsqlConnection connection = new(fixture.MigratorConnection);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            """
            SELECT role_template, status
            FROM platform.memberships
            WHERE user_id = @user_id AND tenant_id = @tenant_id
            """,
            connection);
        command.Parameters.AddWithValue("user_id", userId);
        command.Parameters.AddWithValue("tenant_id", tenantId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync()
            ? (reader.GetString(0), reader.GetString(1))
            : null;
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out JsonElement code)
            ? code.GetString()
            : null;
    }
}
