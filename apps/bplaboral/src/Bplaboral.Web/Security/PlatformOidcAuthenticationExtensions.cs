using System.Security.Claims;

using Bplaboral.Application.Identity;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Bplaboral.Web.Security;

public static class PlatformOidcAuthenticationExtensions
{
    public static IServiceCollection AddBplaboralPlatformOidc(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PlatformOidcOptions>()
            .Bind(configuration.GetSection(PlatformOidcOptions.SectionName))
            .PostConfigure(options =>
            {
                options.Authority = NormalizeOrigin(options.Authority);
                if (string.IsNullOrWhiteSpace(options.Audience))
                {
                    options.Audience = "platform-api";
                }

                if (string.IsNullOrWhiteSpace(options.Issuer) && options.Authority is not null)
                {
                    options.Issuer = options.Authority + "/";
                }

                if (string.IsNullOrWhiteSpace(options.MetadataAddress) && options.Authority is not null)
                {
                    options.MetadataAddress = options.Authority + "/.well-known/openid-configuration";
                }
            })
            .Validate(
                options => !options.Enabled
                    || (IsHttpUrl(options.Authority)
                        && IsHttpUrl(options.Issuer)
                        && IsHttpUrl(options.MetadataAddress)
                        && !string.IsNullOrWhiteSpace(options.Audience)),
                PlatformOidcDefaults.IncompleteConfiguration)
            .ValidateOnStart();

        services.AddAuthentication()
            .AddJwtBearer(PlatformOidcDefaults.SchemeName);

        services.AddOptions<JwtBearerOptions>(PlatformOidcDefaults.SchemeName)
            .Configure<IOptions<PlatformOidcOptions>>((options, oidcAccessor) =>
            {
                PlatformOidcOptions oidc = oidcAccessor.Value;
                options.MapInboundClaims = false;
                options.SaveToken = false;
                options.IncludeErrorDetails = false;
                options.Authority = oidc.Authority;
                options.Audience = oidc.Audience;
                options.MetadataAddress = oidc.MetadataAddress ?? string.Empty;
                options.RequireHttpsMetadata = oidc.RequireHttpsMetadata;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = oidc.Issuer,
                    ValidateAudience = true,
                    ValidAudience = oidc.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.FromSeconds(60),
                    NameClaimType = ClaimsIdentity.DefaultNameClaimType,
                    RoleClaimType = ClaimsIdentity.DefaultRoleClaimType,
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (!oidc.Enabled)
                        {
                            context.NoResult();
                            return Task.CompletedTask;
                        }

                        string? authorization = context.Request.Headers.Authorization;
                        if (!TryReadBearer(authorization, out string? token))
                        {
                            context.NoResult();
                            return Task.CompletedTask;
                        }

                        context.Token = token;
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        if (!oidc.Enabled)
                        {
                            context.Fail("oidc_disabled");
                            return;
                        }

                        ClaimsPrincipal? principal = context.Principal;
                        string? subject = principal?.FindFirstValue("sub");
                        string? email = principal?.FindFirstValue("email");
                        bool emailVerified = bool.TryParse(
                            principal?.FindFirstValue("email_verified"),
                            out bool verified) && verified;

                        if (string.IsNullOrWhiteSpace(subject))
                        {
                            context.Fail("subject_missing");
                            return;
                        }

                        IPlatformIdentityService? identities = context.HttpContext.RequestServices
                            .GetService<IPlatformIdentityService>();
                        if (identities is null)
                        {
                            context.Fail("identity_store_unavailable");
                            return;
                        }

                        PlatformIdentityResult result = await identities.ResolveAsync(
                            subject,
                            email,
                            emailVerified,
                            oidc.LinkByEmail,
                            context.HttpContext.RequestAborted);
                        if (result.Outcome != PlatformIdentityOutcome.Success
                            || result.User is null
                            || result.Tenant is null)
                        {
                            context.Fail("platform_identity_rejected");
                            return;
                        }

                        context.Principal = UserClaimsFactory.Create(
                            result.User,
                            result.Tenant,
                            DateTimeOffset.UtcNow,
                            PlatformOidcDefaults.SchemeName);
                    },
                };
            });

        // The selector is installed even when OIDC is disabled: a Bearer request then reaches the
        // JWT handler, whose configuration fails closed and returns 401, while every browser request
        // keeps using the cookie handler.
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = PlatformOidcDefaults.PolicySchemeName;
                options.DefaultAuthenticateScheme = PlatformOidcDefaults.PolicySchemeName;
                options.DefaultChallengeScheme = PlatformOidcDefaults.PolicySchemeName;
                options.DefaultForbidScheme = PlatformOidcDefaults.PolicySchemeName;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddPolicyScheme(PlatformOidcDefaults.PolicySchemeName, "Bplaboral cookie or platform OIDC", options =>
            {
                options.ForwardDefaultSelector = context =>
                    TryReadBearer(context.Request.Headers.Authorization, out _)
                        ? PlatformOidcDefaults.SchemeName
                        : CookieAuthenticationDefaults.AuthenticationScheme;
            });

        return services;
    }

    private static string? NormalizeOrigin(string? authority)
    {
        return string.IsNullOrWhiteSpace(authority)
            ? null
            : authority.Trim().TrimEnd('/');
    }

    private static bool IsHttpUrl(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static bool TryReadBearer(string? authorization, out string? token)
    {
        const string Prefix = "Bearer ";
        if (!string.IsNullOrWhiteSpace(authorization)
            && authorization.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            token = authorization[Prefix.Length..].Trim();
            if (token.Length > 0)
            {
                return true;
            }
        }

        token = null;
        return false;
    }
}