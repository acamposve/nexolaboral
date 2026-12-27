using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NexoLaboral.Platform.Api.Security;

public sealed class ServiceTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IOptionsMonitor<ServiceTokenOptions> serviceTokenOptions;
    private readonly TimeProvider timeProvider;

    public ServiceTokenAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptionsMonitor<ServiceTokenOptions> serviceTokenOptions,
        TimeProvider timeProvider)
        : base(options, logger, encoder)
    {
        this.serviceTokenOptions = serviceTokenOptions;
        this.timeProvider = timeProvider;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string authorization = this.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authorization)
            || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        string token = authorization["Bearer ".Length..].Trim();
        ServiceTokenValidationResult validation = ServiceTokenValidator.Validate(
            token,
            this.serviceTokenOptions.CurrentValue,
            this.timeProvider.GetUtcNow());

        if (!validation.IsValid)
        {
            this.Logger.LogWarning(
                "Platform service token rejected: {Reason}",
                validation.Error ?? "unknown");
            return Task.FromResult(AuthenticateResult.Fail(validation.Error ?? "invalid_token"));
        }

        List<Claim> claims =
        [
            new Claim(PlatformClaimTypes.AppKey, validation.AppKey!),
            new Claim(PlatformClaimTypes.TenantId, validation.TenantId.ToString()),
        ];

        if (!string.IsNullOrWhiteSpace(validation.TokenId))
        {
            claims.Add(new Claim(PlatformClaimTypes.TokenId, validation.TokenId));
        }

        ClaimsIdentity identity = new(claims, this.Scheme.Name);
        ClaimsPrincipal principal = new(identity);

        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, this.Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        this.Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}
