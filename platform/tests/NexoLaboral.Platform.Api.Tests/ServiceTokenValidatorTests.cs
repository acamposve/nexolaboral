using NexoLaboral.Platform.Api.Security;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class ServiceTokenValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string Secret = "test-secret-for-unit-tests-only";

    private static ServiceTokenOptions Options(int maxLifetimeSeconds = 900) => new()
    {
        Secrets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["avila"] = Secret,
        },
        ClockSkewSeconds = 60,
        MaxLifetimeSeconds = maxLifetimeSeconds,
    };

    [Fact]
    public void Accepts_a_well_formed_token()
    {
        string token = ServiceTokenIssuer.Issue(
            "avila",
            TenantId,
            Secret,
            Now,
            TimeSpan.FromMinutes(5));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(), Now);

        Assert.True(result.IsValid);
        Assert.Equal("avila", result.AppKey);
        Assert.Equal(TenantId, result.TenantId);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Rejects_an_expired_token()
    {
        string token = ServiceTokenIssuer.Issue(
            "avila",
            TenantId,
            Secret,
            Now.AddMinutes(-20),
            TimeSpan.FromMinutes(15));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_expired", result.Error);
    }

    [Fact]
    public void Rejects_a_token_signed_with_another_secret()
    {
        string token = ServiceTokenIssuer.Issue(
            "avila",
            TenantId,
            "another-secret-for-unit-tests",
            Now,
            TimeSpan.FromMinutes(5));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_token_signature", result.Error);
    }

    [Fact]
    public void Rejects_an_unknown_app()
    {
        string token = ServiceTokenIssuer.Issue(
            "unknown",
            TenantId,
            Secret,
            Now,
            TimeSpan.FromMinutes(5));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("unknown_app", result.Error);
    }

    [Fact]
    public void Rejects_a_token_whose_lifetime_exceeds_the_configured_maximum()
    {
        string token = ServiceTokenIssuer.Issue(
            "avila",
            TenantId,
            Secret,
            Now,
            TimeSpan.FromMinutes(15));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(maxLifetimeSeconds: 60), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_lifetime_too_long", result.Error);
    }

    [Fact]
    public void Rejects_a_malformed_token()
    {
        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate("not-a-token", Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_token_format", result.Error);
    }

    [Fact]
    public void Rejects_a_token_that_is_not_yet_valid()
    {
        string token = ServiceTokenIssuer.Issue(
            "avila",
            TenantId,
            Secret,
            Now.AddMinutes(10),
            TimeSpan.FromMinutes(5));

        ServiceTokenValidationResult result =
            ServiceTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_issued_in_future", result.Error);
    }
}
