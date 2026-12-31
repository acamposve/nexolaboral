using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace NexoLaboral.Platform.Api.Identity;

/// <summary>
/// Identity and OpenIddict share one PostgreSQL context and one runtime role. The tables live in the
/// platform schema; the platform control-plane tables keep their existing SQL-migration ownership.
/// </summary>
public sealed class PlatformIdentityDbContext(DbContextOptions<PlatformIdentityDbContext> options)
    : IdentityDbContext<PlatformUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<PlatformOidcApplication> Applications => this.Set<PlatformOidcApplication>();

    public DbSet<PlatformOidcAuthorization> Authorizations => this.Set<PlatformOidcAuthorization>();

    public DbSet<PlatformOidcScope> Scopes => this.Set<PlatformOidcScope>();

    public DbSet<PlatformOidcToken> Tokens => this.Set<PlatformOidcToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        builder.UseOpenIddict<
            PlatformOidcApplication,
            PlatformOidcAuthorization,
            PlatformOidcScope,
            PlatformOidcToken,
            Guid>();

        ConfigureIdentityTables(builder);
        ConfigureOpenIddictTables(builder);
    }

    private static void ConfigureIdentityTables(ModelBuilder builder)
    {
        builder.Entity<PlatformUser>(entity =>
        {
            entity.ToTable("users", "platform");

            entity.Property(user => user.Id).HasColumnName("id");
            entity.Property(user => user.UserName).HasColumnName("user_name").HasMaxLength(256);
            entity.Property(user => user.NormalizedUserName).HasColumnName("normalized_user_name").HasMaxLength(256);
            entity.Property(user => user.Email).HasColumnName("email").HasMaxLength(256).IsRequired();
            entity.Property(user => user.NormalizedEmail).HasColumnName("normalized_email").HasMaxLength(256);
            entity.Property(user => user.EmailConfirmed).HasColumnName("email_confirmed");
            entity.Property(user => user.PasswordHash).HasColumnName("password_hash");
            entity.Property(user => user.SecurityStamp).HasColumnName("security_stamp");
            entity.Property(user => user.ConcurrencyStamp).HasColumnName("concurrency_stamp");
            entity.Property(user => user.PhoneNumber).HasColumnName("phone_number");
            entity.Property(user => user.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
            entity.Property(user => user.TwoFactorEnabled).HasColumnName("two_factor_enabled");
            entity.Property(user => user.LockoutEnd).HasColumnName("lockout_end");
            entity.Property(user => user.LockoutEnabled).HasColumnName("lockout_enabled");
            entity.Property(user => user.AccessFailedCount).HasColumnName("access_failed_count");
            entity.Property(user => user.DisplayName).HasColumnName("display_name").HasMaxLength(200).IsRequired();
            entity.Property(user => user.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(user => user.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").ValueGeneratedOnAdd();
            entity.Property(user => user.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").ValueGeneratedOnAdd();

            entity.HasIndex(user => user.NormalizedEmail)
                .HasDatabaseName("users_normalized_email_key")
                .IsUnique();
        });

        builder.Entity<IdentityRole<Guid>>(entity =>
        {
            entity.ToTable("identity_roles", "platform");
            entity.Property(role => role.Id).HasColumnName("id");
            entity.Property(role => role.Name).HasColumnName("name").HasMaxLength(256);
            entity.Property(role => role.NormalizedName).HasColumnName("normalized_name").HasMaxLength(256);
            entity.Property(role => role.ConcurrencyStamp).HasColumnName("concurrency_stamp");
        });

        builder.Entity<IdentityUserRole<Guid>>(entity =>
        {
            entity.ToTable("identity_user_roles", "platform");
            entity.Property(link => link.UserId).HasColumnName("user_id");
            entity.Property(link => link.RoleId).HasColumnName("role_id");
        });

        builder.Entity<IdentityUserClaim<Guid>>(entity =>
        {
            entity.ToTable("identity_user_claims", "platform");
            entity.Property(claim => claim.Id).HasColumnName("id");
            entity.Property(claim => claim.UserId).HasColumnName("user_id");
            entity.Property(claim => claim.ClaimType).HasColumnName("claim_type");
            entity.Property(claim => claim.ClaimValue).HasColumnName("claim_value");
        });

        builder.Entity<IdentityUserLogin<Guid>>(entity =>
        {
            entity.ToTable("identity_user_logins", "platform");
            entity.Property(login => login.LoginProvider).HasColumnName("login_provider");
            entity.Property(login => login.ProviderKey).HasColumnName("provider_key");
            entity.Property(login => login.ProviderDisplayName).HasColumnName("provider_display_name");
            entity.Property(login => login.UserId).HasColumnName("user_id");
        });

        builder.Entity<IdentityUserToken<Guid>>(entity =>
        {
            entity.ToTable("identity_user_tokens", "platform");
            entity.Property(token => token.UserId).HasColumnName("user_id");
            entity.Property(token => token.LoginProvider).HasColumnName("login_provider");
            entity.Property(token => token.Name).HasColumnName("name");
            entity.Property(token => token.Value).HasColumnName("value");
        });

        builder.Entity<IdentityRoleClaim<Guid>>(entity =>
        {
            entity.ToTable("identity_role_claims", "platform");
            entity.Property(claim => claim.Id).HasColumnName("id");
            entity.Property(claim => claim.RoleId).HasColumnName("role_id");
            entity.Property(claim => claim.ClaimType).HasColumnName("claim_type");
            entity.Property(claim => claim.ClaimValue).HasColumnName("claim_value");
        });
    }

    private static void ConfigureOpenIddictTables(ModelBuilder builder)
    {
        builder.Entity<PlatformOidcApplication>(entity =>
        {
            entity.ToTable("identity_applications", "platform");
            entity.Property(application => application.Id).HasColumnName("id");
            entity.Property(application => application.ApplicationType).HasColumnName("application_type");
            entity.Property(application => application.ClientId).HasColumnName("client_id");
            entity.Property(application => application.ClientSecret).HasColumnName("client_secret");
            entity.Property(application => application.ClientType).HasColumnName("client_type");
            entity.Property(application => application.ConcurrencyToken).HasColumnName("concurrency_token");
            entity.Property(application => application.ConsentType).HasColumnName("consent_type");
            entity.Property(application => application.DisplayName).HasColumnName("display_name");
            entity.Property(application => application.DisplayNames).HasColumnName("display_names");
            entity.Property(application => application.JsonWebKeySet).HasColumnName("json_web_key_set");
            entity.Property(application => application.Permissions).HasColumnName("permissions");
            entity.Property(application => application.PostLogoutRedirectUris).HasColumnName("post_logout_redirect_uris");
            entity.Property(application => application.Properties).HasColumnName("properties");
            entity.Property(application => application.RedirectUris).HasColumnName("redirect_uris");
            entity.Property(application => application.Requirements).HasColumnName("requirements");
            entity.Property(application => application.Settings).HasColumnName("settings");
        });

        builder.Entity<PlatformOidcAuthorization>(entity =>
        {
            entity.ToTable("identity_authorizations", "platform");
            entity.Property(authorization => authorization.Id).HasColumnName("id");
            entity.Property(authorization => authorization.ConcurrencyToken).HasColumnName("concurrency_token");
            entity.Property(authorization => authorization.CreationDate).HasColumnName("creation_date");
            entity.Property(authorization => authorization.Properties).HasColumnName("properties");
            entity.Property(authorization => authorization.Scopes).HasColumnName("scopes");
            entity.Property(authorization => authorization.Status).HasColumnName("status");
            entity.Property(authorization => authorization.Subject).HasColumnName("subject");
            entity.Property(authorization => authorization.Type).HasColumnName("type");
            entity.Property<Guid?>("ApplicationId").HasColumnName("application_id");
        });

        builder.Entity<PlatformOidcScope>(entity =>
        {
            entity.ToTable("identity_scopes", "platform");
            entity.Property(scope => scope.Id).HasColumnName("id");
            entity.Property(scope => scope.ConcurrencyToken).HasColumnName("concurrency_token");
            entity.Property(scope => scope.Description).HasColumnName("description");
            entity.Property(scope => scope.Descriptions).HasColumnName("descriptions");
            entity.Property(scope => scope.DisplayName).HasColumnName("display_name");
            entity.Property(scope => scope.DisplayNames).HasColumnName("display_names");
            entity.Property(scope => scope.Name).HasColumnName("name");
            entity.Property(scope => scope.Properties).HasColumnName("properties");
            entity.Property(scope => scope.Resources).HasColumnName("resources");
        });

        builder.Entity<PlatformOidcToken>(entity =>
        {
            entity.ToTable("identity_tokens", "platform");
            entity.Property(token => token.Id).HasColumnName("id");
            entity.Property(token => token.ConcurrencyToken).HasColumnName("concurrency_token");
            entity.Property(token => token.CreationDate).HasColumnName("creation_date");
            entity.Property(token => token.ExpirationDate).HasColumnName("expiration_date");
            entity.Property(token => token.Payload).HasColumnName("payload");
            entity.Property(token => token.Properties).HasColumnName("properties");
            entity.Property(token => token.RedemptionDate).HasColumnName("redemption_date");
            entity.Property(token => token.ReferenceId).HasColumnName("reference_id");
            entity.Property(token => token.Status).HasColumnName("status");
            entity.Property(token => token.Subject).HasColumnName("subject");
            entity.Property(token => token.Type).HasColumnName("type");
            entity.Property<Guid?>("ApplicationId").HasColumnName("application_id");
            entity.Property<Guid?>("AuthorizationId").HasColumnName("authorization_id");
        });
    }
}
