using Convenciones.Worker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Shouldly;
using Xunit;

namespace Convenciones.UnitTests;

public sealed class WorkerConnectionStringTests
{
    [Fact]
    public void Resolve_reads_the_colon_keys_used_by_the_deployment()
    {
        var configuration = Configuration();

        var connection = WorkerConnectionString.Resolve(configuration);

        connection.ShouldNotBeNull();
        connection.ShouldContain("db.example.test");
        connection.ShouldContain("convenciones");
        connection.ShouldContain("deploy");
    }

    [Fact]
    public void Resolve_keeps_the_require_ssl_default_when_the_mode_is_not_configured()
    {
        var configuration = Configuration();

        var connection = WorkerConnectionString.Resolve(configuration);

        connection.ShouldNotBeNull();
        new NpgsqlConnectionStringBuilder(connection).SslMode.ShouldBe(SslMode.Require);
    }

    [Theory]
    [InlineData("Disable", SslMode.Disable)]
    [InlineData("Prefer", SslMode.Prefer)]
    [InlineData("require", SslMode.Require)]
    public void Resolve_uses_the_configured_ssl_mode(string configured, SslMode expected)
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Database:SslMode"] = configured,
        });

        var connection = WorkerConnectionString.Resolve(configuration);

        connection.ShouldNotBeNull();
        new NpgsqlConnectionStringBuilder(connection).SslMode.ShouldBe(expected);
    }

    [Fact]
    public void Resolve_rejects_an_unknown_ssl_mode()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Database:SslMode"] = "Disablee",
        });

        Should.Throw<InvalidOperationException>(() => WorkerConnectionString.Resolve(configuration));
    }

    [Fact]
    public void Resolve_leaves_a_direct_connection_string_untouched()
    {
        const string direct = "Host=direct.example.test;Database=direct;Username=deploy;Password=not-a-real-password;SslMode=Disable";
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["ConnectionStrings:convenciones"] = direct,
        });

        WorkerConnectionString.Resolve(configuration).ShouldBe(direct);
    }

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Host"] = "db.example.test",
            ["Database:Port"] = "5432",
            ["Database:Name"] = "convenciones",
            ["Database:User"] = "deploy",
            ["Database:Password"] = "not-a-real-password",
        };

        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                values[key] = value;
            }
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }
}
