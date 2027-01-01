using Npgsql;
using Shouldly;
using Xunit;
using Convenciones.Database;

namespace Convenciones.IntegrationTests;

/// <summary>
/// The API, worker and migrator share one <c>Database__SslMode</c> parser; the worker's connection
/// resolver tests cover how it is applied.
/// </summary>
public sealed class DatabaseSslModeTests
{
    [Fact]
    public void The_shared_parser_keeps_require_as_the_default()
    {
        DatabaseSslMode.Parse(null).ShouldBe(SslMode.Require);
        DatabaseSslMode.Parse("   ").ShouldBe(SslMode.Require);
    }

    [Theory]
    [InlineData("Disable", SslMode.Disable)]
    [InlineData("Prefer", SslMode.Prefer)]
    [InlineData("require", SslMode.Require)]
    [InlineData("VerifyCA", SslMode.VerifyCA)]
    public void The_shared_parser_parses_the_supported_modes(string configured, SslMode expected)
    {
        DatabaseSslMode.Parse(configured).ShouldBe(expected);
    }

    [Fact]
    public void The_shared_parser_rejects_an_unknown_mode()
    {
        Should.Throw<InvalidOperationException>(() => DatabaseSslMode.Parse("Disablee"));
    }
}
