using System.Net.Http.Headers;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using NexoLaboral.Platform.Api.Security;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

/// <summary>
/// Starts the real API host against the PostgreSQL test database supplied by
/// scripts/test-integration.sh. Tests are skipped (not failed) when the integration environment is
/// not configured, so the ordinary unit-test run remains self-contained.
/// </summary>
public sealed class PlatformApiFixture : IDisposable
{
    public const string TestTenantId = "11111111-1111-1111-1111-111111111111";

    private readonly PlatformApiFactory? factory;
    private readonly Dictionary<string, string?> previousEnvironment = [];
    private readonly Dictionary<string, string?> factoryConfiguration = [];
    private readonly string oidcKeyDirectory =
        Path.Combine(Path.GetTempPath(), $"platform-oidc-keys-{Guid.NewGuid():N}");

    public PlatformApiFixture()
    {
        this.ReadConnection = Environment.GetEnvironmentVariable("PLATFORM_TEST_READ_CONNECTION");
        this.AdminConnection = Environment.GetEnvironmentVariable("PLATFORM_TEST_ADMIN_CONNECTION");
        this.AuditConnection = Environment.GetEnvironmentVariable("PLATFORM_TEST_AUDIT_CONNECTION");
        this.MigratorConnection = Environment.GetEnvironmentVariable("PLATFORM_TEST_MIGRATOR_CONNECTION");
        this.OperatorSecret = Environment.GetEnvironmentVariable("PLATFORM_TEST_OPERATOR_SECRET");
        this.ServiceSecret = Environment.GetEnvironmentVariable("PLATFORM_TEST_SERVICE_TOKEN_SECRET");

        this.IsConfigured =
            !string.IsNullOrWhiteSpace(this.ReadConnection)
            && !string.IsNullOrWhiteSpace(this.AdminConnection)
            && !string.IsNullOrWhiteSpace(this.AuditConnection)
            && !string.IsNullOrWhiteSpace(this.OperatorSecret)
            && !string.IsNullOrWhiteSpace(this.ServiceSecret);

        if (this.IsConfigured)
        {
            this.SetEnvironment("ConnectionStrings__Platform", this.ReadConnection);
            this.SetEnvironment("ConnectionStrings__PlatformAdmin", this.AdminConnection);
            this.SetEnvironment("ConnectionStrings__PlatformAudit", this.AuditConnection);
            this.SetEnvironment("Platform__OperatorTokens__Secret", this.OperatorSecret);
            this.SetEnvironment("Platform__ServiceTokens__Secrets__avila", this.ServiceSecret);

            this.factory = new PlatformApiFactory(this.BuildConfiguration(new Dictionary<string, string?>()));
            foreach ((string key, string? value) in this.factory.Configuration)
            {
                this.factoryConfiguration[key] = value;
            }
        }
    }

    public bool IsConfigured { get; }

    public string? ReadConnection { get; }

    public string? AdminConnection { get; }

    public string? AuditConnection { get; }

    public string? MigratorConnection { get; }

    public string? OperatorSecret { get; }

    public string? ServiceSecret { get; }

    public HttpClient CreateClient(string token)
    {
        if (!this.IsConfigured || this.factory is null)
        {
            throw new InvalidOperationException("The integration environment is not configured.");
        }

        HttpClient client = this.factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public HttpClient CreateAnonymousClient()
    {
        if (!this.IsConfigured || this.factory is null)
        {
            throw new InvalidOperationException("The integration environment is not configured.");
        }

        return this.factory.CreateClient();
    }

    /// <summary>
    /// Creates an isolated host instance with configuration overrides, used by tests that need
    /// small rate limits without affecting the shared fixture's partitions.
    /// </summary>
    public WebApplicationFactory<Program> CreateFactoryWithOverrides(
        IReadOnlyDictionary<string, string?> overrides)
    {
        if (!this.IsConfigured)
        {
            throw new InvalidOperationException("The integration environment is not configured.");
        }

        return new PlatformApiFactory(this.BuildConfiguration(overrides));
    }

    public string CreateOperatorToken(params string[] scopes)
    {
        if (!this.IsConfigured)
        {
            throw new InvalidOperationException("The integration environment is not configured.");
        }

        return OperatorTokenIssuer.Issue(
            "integration-operator",
            scopes,
            this.OperatorSecret!,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5));
    }

    public string CreateServiceToken()
    {
        if (!this.IsConfigured)
        {
            throw new InvalidOperationException("The integration environment is not configured.");
        }

        return ServiceTokenIssuer.Issue(
            "avila",
            Guid.Parse(TestTenantId),
            this.ServiceSecret!,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5));
    }

    public void Dispose()
    {
        this.factory?.Dispose();
        foreach ((string name, string? value) in this.previousEnvironment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        if (Directory.Exists(this.oidcKeyDirectory))
        {
            Directory.Delete(this.oidcKeyDirectory, recursive: true);
        }
    }

    private Dictionary<string, string?> BuildConfiguration(
        IReadOnlyDictionary<string, string?> overrides)
    {
        Dictionary<string, string?> configuration = new()
        {
            ["ConnectionStrings:Platform"] = this.ReadConnection,
            ["ConnectionStrings:PlatformAdmin"] = this.AdminConnection,
            ["ConnectionStrings:PlatformAudit"] = this.AuditConnection,
            ["Platform:OperatorTokens:Secret"] = this.OperatorSecret,
            ["Platform:OperatorTokens:ClockSkewSeconds"] = "60",
            ["Platform:OperatorTokens:MaxLifetimeSeconds"] = "900",
            ["Platform:ServiceTokens:Secrets:avila"] = this.ServiceSecret,
            ["Platform:ServiceTokens:ClockSkewSeconds"] = "60",
            ["Platform:ServiceTokens:MaxLifetimeSeconds"] = "900",
            // The shared fixture keeps generous limits because every test class shares one
            // partition (same actor and remote IP); rate limit tests use their own host.
            ["RateLimiting:Enabled"] = "true",
            ["RateLimiting:AdminPermitLimit"] = "10000",
            ["RateLimiting:AdminWindowSeconds"] = "60",
            ["RateLimiting:EvaluatePermitLimit"] = "10000",
            ["RateLimiting:EvaluateWindowSeconds"] = "60",
            ["RateLimiting:EvaluateQueueLimit"] = "0",
            ["RateLimiting:UnauthenticatedPermitLimit"] = "10000",
            ["RateLimiting:UnauthenticatedWindowSeconds"] = "60",
            ["Platform:Oidc:Issuer"] = "http://localhost",
            ["Platform:Oidc:Audience"] = "platform-api",
            ["Platform:Oidc:KeyDirectory"] = this.oidcKeyDirectory,
        };

        foreach ((string key, string? value) in overrides)
        {
            configuration[key] = value;
        }

        return configuration;
    }

    private void SetEnvironment(string name, string? value)
    {
        this.previousEnvironment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    private sealed class PlatformApiFactory : WebApplicationFactory<Program>
    {
        private readonly IReadOnlyDictionary<string, string?> configuration;

        public PlatformApiFactory(IReadOnlyDictionary<string, string?> configuration)
        {
            this.configuration = configuration;
        }

        public IReadOnlyDictionary<string, string?> Configuration => this.configuration;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configurationBuilder) =>
                configurationBuilder.AddInMemoryCollection(this.configuration));
        }
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<PlatformApiFixture>
{
    public const string Name = "platform-integration";
}
