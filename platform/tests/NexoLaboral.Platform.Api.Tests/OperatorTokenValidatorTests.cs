using NexoLaboral.Platform.Api.Security;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class OperatorTokenValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private const string Secret = "operator-test-secret-for-unit-tests-only";

    private static OperatorTokenOptions Options(int maxLifetimeSeconds = 900) => new()
    {
        Secret = Secret,
        ClockSkewSeconds = 60,
        MaxLifetimeSeconds = maxLifetimeSeconds,
    };

    [Fact]
    public void Accepts_a_well_formed_operator_token()
    {
        string token = OperatorTokenIssuer.Issue(
            "acamposve",
            ["platform.admin", "platform.audit.read"],
            Secret,
            Now,
            TimeSpan.FromMinutes(5));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(token, Options(), Now);

        Assert.True(result.IsValid);
        Assert.Equal("acamposve", result.Subject);
        Assert.Equal(["platform.admin", "platform.audit.read"], result.Scopes);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Rejects_an_expired_operator_token()
    {
        string token = OperatorTokenIssuer.Issue(
            "acamposve",
            ["platform.admin"],
            Secret,
            Now.AddMinutes(-20),
            TimeSpan.FromMinutes(15));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_expired", result.Error);
    }

    [Fact]
    public void Rejects_an_operator_token_signed_with_another_secret()
    {
        string token = OperatorTokenIssuer.Issue(
            "acamposve",
            ["platform.admin"],
            "another-operator-secret",
            Now,
            TimeSpan.FromMinutes(5));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_token_signature", result.Error);
    }

    [Fact]
    public void Rejects_a_token_without_an_operator_prefix()
    {
        string serviceToken = ServiceTokenIssuer.Issue(
            "avila",
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "service-secret",
            Now,
            TimeSpan.FromMinutes(5));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(serviceToken, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_token_format", result.Error);
    }

    [Fact]
    public void Rejects_a_token_whose_lifetime_exceeds_the_configured_maximum()
    {
        string token = OperatorTokenIssuer.Issue(
            "acamposve",
            ["platform.admin"],
            Secret,
            Now,
            TimeSpan.FromMinutes(15));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(token, Options(maxLifetimeSeconds: 60), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_lifetime_too_long", result.Error);
    }

    [Fact]
    public void Rejects_a_token_that_is_not_yet_valid()
    {
        string token = OperatorTokenIssuer.Issue(
            "acamposve",
            ["platform.admin"],
            Secret,
            Now.AddMinutes(10),
            TimeSpan.FromMinutes(5));

        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate(token, Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("token_issued_in_future", result.Error);
    }

    [Fact]
    public void Rejects_a_malformed_operator_token()
    {
        OperatorTokenValidationResult result =
            OperatorTokenValidator.Validate("op1.not-a-token", Options(), Now);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_token_format", result.Error);
    }
}
