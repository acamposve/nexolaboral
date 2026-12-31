using System.Globalization;
using System.Net;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;

using NexoLaboral.Platform.Api;
using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Domain;
using NexoLaboral.Platform.Api.Endpoints;
using NexoLaboral.Platform.Api.Identity;
using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

string? platformConnectionString = builder.Configuration.GetConnectionString("Platform");
string? platformAdminConnectionString = builder.Configuration.GetConnectionString("PlatformAdmin");
string? platformAuditConnectionString = builder.Configuration.GetConnectionString("PlatformAudit");

// Stage and production must never start without all three runtime database paths. Development may
// start without them so /health and /version can be exercised while a database is being provisioned;
// /health/ready, evaluation, catalogs and administrative endpoints fail closed until configured.
if ((string.IsNullOrWhiteSpace(platformConnectionString)
        || string.IsNullOrWhiteSpace(platformAdminConnectionString)
        || string.IsNullOrWhiteSpace(platformAuditConnectionString))
    && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("CONFIG_DATABASE_MISSING");
}

// A persistent key ring is required once OIDC cookies, CSRF and the dashboard exist. F0 does not
// implement those flows, but configuring the path now avoids creating throwaway keys on every
// container restart and makes the deployment fail closed if the directory is unwritable.
string? dataProtectionKeyRingPath = builder.Configuration["DataProtection:KeyRingPath"];
if (!string.IsNullOrWhiteSpace(dataProtectionKeyRingPath))
{
    Directory.CreateDirectory(dataProtectionKeyRingPath);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyRingPath))
        .SetApplicationName("nexolaboral-platform");
}

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton(new PlatformDatabases(
    platformConnectionString,
    platformAdminConnectionString,
    platformAuditConnectionString));
builder.Services.AddSingleton<PostgresEntitlementStore>();
builder.Services.AddSingleton<PlatformCatalogStore>();
builder.Services.AddSingleton<PlatformAuditWriter>();
builder.Services.AddSingleton<PlatformAdminStore>();
builder.Services.AddSingleton<PlatformAuditReader>();
builder.Services.AddSingleton<EntitlementEvaluator>();
builder.Services.AddSingleton<BuildInfo>();
builder.Services.AddProblemDetails();

// Idempotency retention: purges expired platform.idempotency_keys rows on the admin connection.
// Disabled in Development so local runs without a database do not log a purge warning every cycle.
builder.Services.Configure<IdempotencyRetentionOptions>(
    builder.Configuration.GetSection(IdempotencyRetentionOptions.SectionName));
if (!builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<IdempotencyRetentionJob>();
}

builder.Services.Configure<ServiceTokenOptions>(
    builder.Configuration.GetSection("Platform:ServiceTokens"));
builder.Services.Configure<OperatorTokenOptions>(
    builder.Configuration.GetSection("Platform:OperatorTokens"));

builder.Services.AddPlatformRateLimiting(builder.Configuration);

// The identity provider is enabled whenever the administrative database role is configured. In
// Development without a database the health/version surface still starts; the OIDC endpoints are
// simply absent instead of failing every request against an unconfigured provider.
bool identityProviderEnabled = !string.IsNullOrWhiteSpace(platformAdminConnectionString);
if (identityProviderEnabled)
{
    builder.Services.AddPlatformOidc(
        builder.Configuration,
        builder.Environment,
        platformAdminConnectionString!);
}

builder.Services
    .AddAuthentication(options =>
    {
        // AddIdentity configures the Identity cookie as the default scheme. The platform API's
        // service-token endpoints must keep their original default-authenticate/challenge behaviour;
        // OIDC endpoints select the cookie or validation scheme explicitly.
        options.DefaultScheme = ServiceTokenDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = ServiceTokenDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = ServiceTokenDefaults.AuthenticationScheme;
        options.DefaultSignInScheme = ServiceTokenDefaults.AuthenticationScheme;
        options.DefaultForbidScheme = ServiceTokenDefaults.AuthenticationScheme;
    })
    .AddScheme<AuthenticationSchemeOptions, ServiceTokenAuthenticationHandler>(
        ServiceTokenDefaults.AuthenticationScheme,
        _ => { });

// Default deny: every endpoint requires an authenticated principal unless it explicitly opts out
// with AllowAnonymous. Health and version are the only anonymous endpoints in F0.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build())
    .AddPolicy(PlatformPolicies.Service, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(PlatformClaimTypes.TokenType, PlatformTokenTypes.Service))
    .AddPolicy(PlatformPolicies.Admin, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(PlatformClaimTypes.Scope, PlatformScopes.Admin))
    .AddPolicy(PlatformPolicies.AuditRead, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(PlatformClaimTypes.Scope, PlatformScopes.AuditRead));

// Behind Caddy (or any reverse proxy) the socket address is the proxy, not the client. Processing
// X-Forwarded-For/X-Forwarded-Proto restores the real client IP for the rate-limit partitions.
// Security: only proxies explicitly listed in ForwardedHeaders:KnownProxies are trusted. The
// default loopback networks are cleared, unparseable entries fail startup, and a client cannot
// spoof its IP by sending its own X-Forwarded-For because untrusted proxies' headers are ignored.
// Caddy sets X-Forwarded-For automatically for every proxied request.
IPAddress[] knownProxies = ParseKnownProxies(
    builder.Configuration["ForwardedHeaders:KnownProxies"]);
bool useForwardedHeaders = knownProxies.Length > 0;
if (useForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (IPAddress proxy in knownProxies)
        {
            options.KnownProxies.Add(proxy);
        }
    });
}

WebApplication app = builder.Build();

if (useForwardedHeaders)
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/problem+json; charset=utf-8";
    context.Response.Headers.CacheControl = "no-store";
    ProblemDetails problem = new()
    {
        Status = StatusCodes.Status500InternalServerError,
        Title = "Internal server error",
        Detail = "The request could not be processed.",
        Type = "urn:nexolaboral:problem:internal_error",
    };
    problem.Extensions["code"] = "internal_error";
    await context.Response.WriteAsJsonAsync(problem);
}));

app.UseMiddleware<CorrelationIdMiddleware>();

// The rate limiter runs after authentication (so its partitions can use the authenticated actor)
// and before authorization so anonymous/401 traffic is partitioned by remote IP too. Endpoint
// policies (RequireRateLimiting) are enforced by the routing middleware.
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapVersionEndpoints();
app.MapEntitlementEndpoints();
app.MapCatalogEndpoints();
app.MapAdminEndpoints();
app.MapAdminAuditEndpoints();
if (identityProviderEnabled)
{
    app.MapOidcEndpoints();
    app.MapAdminUserEndpoints();
}

app.Run();

static IPAddress[] ParseKnownProxies(string? configured)
{
    if (string.IsNullOrWhiteSpace(configured))
    {
        return [];
    }

    List<IPAddress> parsed = [];
    foreach (string raw in configured.Split(
        ',',
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (!TryParseKnownProxy(raw, out IPAddress? proxy) || proxy is null)
        {
            throw new InvalidOperationException(
                $"CONFIG_FORWARDED_HEADERS_INVALID: ForwardedHeaders:KnownProxies entry '{raw}' is not a valid explicit IP address.");
        }

        parsed.Add(proxy);
    }

    if (parsed.Count == 0)
    {
        throw new InvalidOperationException(
            "CONFIG_FORWARDED_HEADERS_INVALID: ForwardedHeaders:KnownProxies is configured but contains no explicit IP address.");
    }

    return [.. parsed];
}

static bool TryParseKnownProxy(string value, out IPAddress? address)
{
    address = null;
    if (string.IsNullOrWhiteSpace(value)
        || value.Contains('/')
        || value.Contains('*'))
    {
        return false;
    }

    if (value.Contains(':'))
    {
        // Structural parity with deploy/stage-f1/validate-env.sh: IPv4-mapped and unspecified
        // IPv6 addresses are not accepted as trusted proxies.
        if (value.Contains('.') || value == "::")
        {
            return false;
        }

        return IPAddress.TryParse(value, out address);
    }

    string[] octets = value.Split('.');
    if (octets.Length != 4)
    {
        return false;
    }

    foreach (string octet in octets)
    {
        if (octet.Length is 0 or > 3)
        {
            return false;
        }

        foreach (char character in octet)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        if (!byte.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }
    }

    return IPAddress.TryParse(value, out address);
}

public partial class Program;
