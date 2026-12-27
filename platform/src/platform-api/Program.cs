using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

using NexoLaboral.Platform.Api;
using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Domain;
using NexoLaboral.Platform.Api.Endpoints;
using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

string? platformConnectionString = builder.Configuration.GetConnectionString("Platform");

// Stage and production must never start without a persistence target. Development may start
// without one so /health and /version can be exercised while a database is being provisioned;
// /health/ready and entitlement evaluation fail closed until it is configured.
if (string.IsNullOrWhiteSpace(platformConnectionString) && !builder.Environment.IsDevelopment())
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
builder.Services.AddSingleton(new PlatformDatabase(platformConnectionString));
builder.Services.AddSingleton<PostgresEntitlementStore>();
builder.Services.AddSingleton<EntitlementEvaluator>();
builder.Services.AddSingleton<BuildInfo>();
builder.Services.AddProblemDetails();

builder.Services.Configure<ServiceTokenOptions>(
    builder.Configuration.GetSection("Platform:ServiceTokens"));

builder.Services
    .AddAuthentication(ServiceTokenDefaults.AuthenticationScheme)
    .AddScheme<AuthenticationSchemeOptions, ServiceTokenAuthenticationHandler>(
        ServiceTokenDefaults.AuthenticationScheme,
        _ => { });

// Default deny: every endpoint requires an authenticated principal unless it explicitly opts out
// with AllowAnonymous. Health and version are the only anonymous endpoints in F0.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build());

WebApplication app = builder.Build();

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/problem+json; charset=utf-8";
    context.Response.Headers.CacheControl = "no-store";
    await context.Response.WriteAsJsonAsync(new ProblemDetails
    {
        Status = StatusCodes.Status500InternalServerError,
        Title = "Internal server error",
        Detail = "The request could not be processed.",
        Type = "urn:nexolaboral:problem:internal_error",
    });
}));

app.MapHealthEndpoints();
app.MapVersionEndpoints();
app.MapEntitlementEndpoints();

app.Run();

public partial class Program;
