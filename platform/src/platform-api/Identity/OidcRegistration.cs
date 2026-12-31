using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using NexoLaboral.Platform.Api.Security;

using OpenIddict.Abstractions;

namespace NexoLaboral.Platform.Api.Identity;

public static class OidcRegistration
{
    public static IServiceCollection AddPlatformOidc(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string adminConnectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);

        OidcOptions oidc = configuration
            .GetSection(OidcOptions.SectionName)
            .Get<OidcOptions>() ?? new OidcOptions();

        OidcKeyRing keyRing = ResolveKeyRing(configuration, environment, oidc);
        services.AddSingleton(keyRing);
        services.Configure<OidcOptions>(configuration.GetSection(OidcOptions.SectionName));
        services.AddScoped<OidcClaimsService>();
        services.AddAntiforgery();

        services.AddDbContext<PlatformIdentityDbContext>(options =>
            options.UseNpgsql(adminConnectionString));

        services
            .AddIdentity<PlatformUser, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.SignIn.RequireConfirmedEmail = false;
            })
            .AddEntityFrameworkStores<PlatformIdentityDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<PlatformUserProvisioner>();

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/connect/login";
            options.LogoutPath = "/connect/logout";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.Cookie.Name = environment.IsDevelopment()
                ? "nexolaboral-oidc"
                : "__Host-nexolaboral-oidc";
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = true;
        });

        services
            .AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore()
                    .UseDbContext<PlatformIdentityDbContext>()
                    .ReplaceDefaultEntities<
                        PlatformOidcApplication,
                        PlatformOidcAuthorization,
                        PlatformOidcScope,
                        PlatformOidcToken,
                        Guid>();
            })
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris("/connect/authorize", "/oauth2/authorize");
                options.SetTokenEndpointUris("/connect/token", "/oauth2/token");
                options.SetUserInfoEndpointUris("/connect/userinfo", "/oauth2/userinfo");
                options.SetEndSessionEndpointUris("/connect/logout", "/oauth2/endsession");
                options.SetConfigurationEndpointUris("/.well-known/openid-configuration");
                options.SetJsonWebKeySetEndpointUris("/.well-known/jwks", "/.well-known/jwks.json");

                options.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                options.AllowRefreshTokenFlow();
                options.RegisterScopes(
                    OpenIddictConstants.Scopes.OpenId,
                    OpenIddictConstants.Scopes.Profile,
                    OpenIddictConstants.Scopes.Email,
                    OpenIddictConstants.Scopes.OfflineAccess,
                    "roles",
                    PlatformScopes.Admin,
                    PlatformScopes.AuditRead);

                options.SetAccessTokenLifetime(TimeSpan.FromMinutes(10));
                options.SetIdentityTokenLifetime(TimeSpan.FromMinutes(10));
                options.SetRefreshTokenLifetime(TimeSpan.FromHours(8));
                options.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(5));

                // Access tokens are signed JWTs validated by the applications through JWKS. The
                // short-lived authorization codes and refresh tokens remain encrypted.
                options.DisableAccessTokenEncryption();
                options.AddSigningKey(keyRing.SigningKey);
                options.AddEncryptionKey(keyRing.EncryptionKey);

                if (!string.IsNullOrWhiteSpace(oidc.Issuer))
                {
                    options.SetIssuer(oidc.Issuer);
                }

                var aspNetCore = options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough();

                if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
                {
                    // Tests and local HTTP development do not terminate TLS. Stage and production
                    // keep OpenIddict's HTTPS requirement and rely on the trusted proxy headers.
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
            });

        return services;
    }

    private static OidcKeyRing ResolveKeyRing(
        IConfiguration configuration,
        IHostEnvironment environment,
        OidcOptions oidc)
    {
        string? keyDirectory = oidc.KeyDirectory;

        if (string.IsNullOrWhiteSpace(keyDirectory))
        {
            string? dataProtectionPath = configuration["DataProtection:KeyRingPath"];
            if (!string.IsNullOrWhiteSpace(dataProtectionPath))
            {
                keyDirectory = Path.Combine(dataProtectionPath, "oidc");
            }
        }

        if (!string.IsNullOrWhiteSpace(keyDirectory))
        {
            return OidcKeyRing.LoadOrCreate(keyDirectory);
        }

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            return OidcKeyRing.Ephemeral();
        }

        throw new InvalidOperationException(
            "CONFIG_OIDC_KEY_DIRECTORY_MISSING: configure Platform:Oidc:KeyDirectory or " +
            "DataProtection:KeyRingPath before starting the provider outside Development.");
    }
}
