using Bplaboral.Application.Identity;
using Bplaboral.Domain.Identity;
using Bplaboral.Domain.Tenancy;
using Bplaboral.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Bplaboral.Infrastructure.Identity;

/// <summary>
/// Resolves the platform <c>sub</c> against the local identity registry. A first sign-in may link
/// an existing local account by its verified e-mail; the link is persisted once and future
/// sign-ins use the subject only.
/// </summary>
public sealed class PlatformIdentityService : IPlatformIdentityService
{
    private readonly BplaboralDbContext context;
    private readonly TimeProvider timeProvider;

    public PlatformIdentityService(BplaboralDbContext context, TimeProvider timeProvider)
    {
        this.context = context;
        this.timeProvider = timeProvider;
    }

    public async Task<PlatformIdentityResult> ResolveAsync(
        string subject,
        string? email,
        bool emailVerified,
        bool linkByEmail,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Trim().Length > AppUser.MaxPlatformSubjectLength)
        {
            return new PlatformIdentityResult(PlatformIdentityOutcome.NotFound, null, null);
        }

        string trimmedSubject = subject.Trim();
        this.context.EnableIdentityLookup();

        AppUser? user = await this.context.AppUsers
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(candidate => candidate.PlatformSubject == trimmedSubject, cancellationToken);

        if (user is null)
        {
            if (!linkByEmail || !emailVerified || string.IsNullOrWhiteSpace(email))
            {
                return new PlatformIdentityResult(PlatformIdentityOutcome.NotFound, null, null);
            }

            string normalizedEmail = email.Trim().ToLowerInvariant();
            List<AppUser> candidates = await this.context.AppUsers
                .IgnoreQueryFilters()
                .Where(candidate => candidate.NormalizedEmail == normalizedEmail)
                .Take(2)
                .ToListAsync(cancellationToken);

            if (candidates.Count > 1)
            {
                return new PlatformIdentityResult(PlatformIdentityOutcome.AmbiguousEmail, null, null);
            }

            user = candidates.SingleOrDefault();
            if (user is null)
            {
                return new PlatformIdentityResult(PlatformIdentityOutcome.NotFound, null, null);
            }

            if (user.PlatformSubject is not null)
            {
                return new PlatformIdentityResult(PlatformIdentityOutcome.SubjectConflict, null, null);
            }

            DateTimeOffset linkedAt = this.timeProvider.GetUtcNow();
            user.LinkPlatformSubject(trimmedSubject, linkedAt);
            try
            {
                await this.context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return new PlatformIdentityResult(PlatformIdentityOutcome.SubjectConflict, null, null);
            }
        }

        Tenant? tenant = await this.context.Tenants
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(candidate => candidate.Id == user.TenantId, cancellationToken);
        if (tenant is null)
        {
            return new PlatformIdentityResult(PlatformIdentityOutcome.NotFound, null, null);
        }

        if (tenant.Kind == TenantKind.ReferenceTest && user.Role != UserRole.PlatformAdmin)
        {
            return new PlatformIdentityResult(PlatformIdentityOutcome.ReferenceTenantDenied, user, tenant);
        }

        if (user.GetSignInBlockReason(this.timeProvider.GetUtcNow()) != SignInBlockReason.None)
        {
            return new PlatformIdentityResult(PlatformIdentityOutcome.Blocked, user, tenant);
        }

        return new PlatformIdentityResult(PlatformIdentityOutcome.Success, user, tenant);
    }
}