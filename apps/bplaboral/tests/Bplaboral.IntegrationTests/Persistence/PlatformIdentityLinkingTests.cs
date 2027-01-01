using Bplaboral.Application.Identity;
using Bplaboral.Application.Tenancy;
using Bplaboral.Domain.Identity;
using Bplaboral.Domain.Tenancy;
using Bplaboral.Infrastructure.Identity;
using Bplaboral.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Bplaboral.IntegrationTests.Persistence;

/// <summary>
/// The platform subject is the stable identity after the first sign-in. Linking an existing local
/// account by a verified e-mail is persisted once and remains under the same tenant/RLS boundary.
/// </summary>
public sealed class PlatformIdentityLinkingTests
{
    private const string Subject = "22222222-2222-2222-2222-222222222222";
    private const string Email = "platform-link@example.invalid";

    [SkippableFact]
    public async Task Verified_email_links_the_local_account_and_subsequent_lookup_uses_the_subject()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();

        await using (BplaboralDbContext seed = database.CreateContext())
        {
            await seed.Database.MigrateAsync();
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            seed.Tenants.Add(Tenant.CreateCustomer(10, "Synthetic tenant"));
            seed.AppUsers.Add(AppUser.Create(
                10,
                Email,
                Email,
                "synthetic-hash",
                UserRole.Customer,
                false,
                null,
                false,
                now));
            await seed.SaveChangesAsync();
        }

        await using (BplaboralDbContext anonymous = database.CreateContext(TenantContext.Anonymous))
        {
            var service = new PlatformIdentityService(anonymous, TimeProvider.System);

            PlatformIdentityResult linked = await service.ResolveAsync(
                Subject,
                Email,
                emailVerified: true,
                linkByEmail: true);
            Assert.Equal(PlatformIdentityOutcome.Success, linked.Outcome);
            Assert.Equal(10, linked.Tenant?.Id);
            Assert.Equal(Subject, linked.User?.PlatformSubject);

            PlatformIdentityResult bySubject = await service.ResolveAsync(
                Subject,
                "different@example.invalid",
                emailVerified: false,
                linkByEmail: false);
            Assert.Equal(PlatformIdentityOutcome.Success, bySubject.Outcome);
            Assert.Equal(linked.User?.Id, bySubject.User?.Id);
        }

        await using BplaboralDbContext verify = database.CreateContext();
        AppUser persisted = await verify.AppUsers
            .IgnoreQueryFilters()
            .SingleAsync(user => user.PlatformSubject == Subject);
        Assert.Equal(Email, persisted.NormalizedEmail);
        Assert.Equal(10, persisted.TenantId);
    }

    [SkippableFact]
    public async Task Unverified_email_does_not_link_a_local_account()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();

        await using (BplaboralDbContext seed = database.CreateContext())
        {
            await seed.Database.MigrateAsync();
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            seed.Tenants.Add(Tenant.CreateCustomer(10, "Synthetic tenant"));
            seed.AppUsers.Add(AppUser.Create(
                10,
                Email,
                Email,
                "synthetic-hash",
                UserRole.Customer,
                false,
                null,
                false,
                now));
            await seed.SaveChangesAsync();
        }

        await using (BplaboralDbContext anonymous = database.CreateContext(TenantContext.Anonymous))
        {
            var service = new PlatformIdentityService(anonymous, TimeProvider.System);
            PlatformIdentityResult result = await service.ResolveAsync(
                Subject,
                Email,
                emailVerified: false,
                linkByEmail: true);

            Assert.Equal(PlatformIdentityOutcome.NotFound, result.Outcome);
        }

        await using BplaboralDbContext verify = database.CreateContext();
        AppUser persisted = await verify.AppUsers
            .IgnoreQueryFilters()
            .SingleAsync(user => user.NormalizedEmail == Email);
        Assert.Null(persisted.PlatformSubject);
    }
}