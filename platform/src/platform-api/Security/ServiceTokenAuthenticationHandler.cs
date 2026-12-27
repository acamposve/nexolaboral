using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NexoLaboral.Platform.Api.Security;

/// <summary>
/// Authenticates the two temporary F0/F0.1 bearer-token bridges:
///   v1.*   app service token (app + tenant; evaluation/catalog clients)
///   op1.*  operator token (subject + scopes; administrative API and dashboard)
/// End-user OIDC authentication (ADR-001) replaces both before production.
/// </summary>
public sealed class ServiceTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string OperatorTokenPrefix = "op1.";
    private readonly IOptionsMonitor<ServiceTokenOptions> serviceTokenOptions;
    private readonly IOptionsMonitor<OperatorTokenOptions> operatorTokenOptions;
    private readonly TimeProvider timeProvider;

    public ServiceTokenAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptionsMonitor<ServiceTokenOptions> serviceTokenOptions,
        IOptionsMonitor<OperatorTokenOptions> operatorTokenOptions,
        TimeProvider timeProvider)
        : base(options, logger, encoder)
    {
        this.serviceTokenOptions = serviceTokenOptions;
        this.operatorTokenOptions = operatorTokenOptions;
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
        DateTimeOffset now = this.timeProvider.GetUtcNow();

        if (token.StartsWith(OperatorTokenPrefix, StringComparison.Ordinal))
        {
            return Task.FromResult(this.AuthenticateOperator(token, now));
        }

        return Task.FromResult(this.AuthenticateServiceToken(token, now));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        this.Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }

    private AuthenticateResult AuthenticateServiceToken(string token, DateTimeOffset now)
    {
        ServiceTokenValidationResult validation = ServiceTokenValidator.Validate(
            token,
            this.serviceTokenOptions.CurrentValue,
            now);

        if (!validation.IsValid)
        {
            this.Logger.LogWarning(
                "Platform service token rejected: {Reason}",
                validation.Error ?? "unknown");
            return AuthenticateResult.Fail(validation.Error ?? "invalid_service_token");
        }

        List<Claim> claims =
        [
            new Claim(PlatformClaimTypes.AppKey, validation.AppKey!),
            new Claim(PlatformClaimTypes.TenantId, validation.TenantId.ToString()),
            new Claim(PlatformClaimTypes.TokenType, PlatformTokenTypes.Service),
        ];

        AddOptionalTokenId(claims, validation.TokenId);
        return Success(claims);
    }

    private AuthenticateResult AuthenticateOperator(string token, DateTimeOffset now)
    {
        OperatorTokenValidationResult validation = OperatorTokenValidator.Validate(
            token,
            this.operatorTokenOptions.CurrentValue,
            now);

        if (!validation.IsValid)
        {
            this.Logger.LogWarning(
                "Platform operator token rejected: {Reason}",
                validation.Error ?? "unknown");
            return AuthenticateResult.Fail(validation.Error ?? "invalid_operator_token");
        }

        List<Claim> claims =
        [
            new Claim(PlatformClaimTypes.Subject, validation.Subject!),
            new Claim(PlatformClaimTypes.TokenType, PlatformTokenTypes.Operator),
        ];

        claims.AddRange(validation.Scopes.Select(scope => new Claim(PlatformClaimTypes.Scope, scope)));
        AddOptionalTokenId(claims, validation.TokenId);
        return Success(claims);
    }

    private static void AddOptionalTokenId(List<Claim> claims, string? tokenId)
    {
        if (!string.IsNullOrWhiteSpace(tokenId))
        {
            claims.Add(new Claim(PlatformClaimTypes.TokenId, tokenId));
        }
    }

    private AuthenticateResult Success(IEnumerable<Claim> claims)
    {
        ClaimsIdentity identity = new(claims, this.Scheme.Name);
        ClaimsPrincipal principal = new(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, this.Scheme.Name));
    }
}
