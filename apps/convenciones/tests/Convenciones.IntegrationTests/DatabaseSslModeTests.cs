using Npgsql;
using Shouldly;
using Xunit;
using ApiDatabaseSslMode = Convenciones.Api.Infrastructure.DatabaseSslMode;
using MigratorDatabaseSslMode = Convenciones.Migrator.DatabaseSslMode;

namespace Convenciones.IntegrationTests;

/// <summary>
/// The API and the migrator must read the same <c>Database__SslMode</c> contract as the worker; the
/// worker has its own connection resolver tests.
/// </summary>
public sealed class DatabaseSslModeTests
{
    [Fact]
    public void Both_api_and_migrator_keep_require_as_the_default()
    {
        ApiDatabaseSslMode.Parse(null).ShouldBe(SslMode.Require);
        ApiDatabaseSslMode.Parse("   ").ShouldBe(SslMode.Require);
        MigratorDatabaseSslMode.Parse(null).ShouldBe(SslMode.Require);
        MigratorDatabaseSslMode.Parse("   ").ShouldBe(SslMode.Require);
    }

    [Theory]
    [InlineData("Disable", SslMode.Disable)]
    [InlineData("Prefer", SslMode.Prefer)]
    [InlineData("require", SslMode.Require)]
    [InlineData("VerifyCA", SslMode.VerifyCA)]
    public void Both_api_and_migrator_parse_the_supported_modes(string configured, SslMode expected)
    {
        ApiDatabaseSslMode.Parse(configured).ShouldBe(expected);
        MigratorDatabaseSslMode.Parse(configured).ShouldBe(expected);
    }

    [Fact]
    public void Both_api_and_migrator_reject_an_unknown_mode()
    {
        Should.Throw<InvalidOperationException>(() => ApiDatabaseSslMode.Parse("Disablee"));
        Should.Throw<InvalidOperationException>(() => MigratorDatabaseSslMode.Parse("Disablee"));
    }
}
