using Npgsql;

using NexoLaboral.Platform.Api.Infrastructure;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class DatabaseFailuresTests
{
    [Fact]
    public void Insufficient_privilege_is_non_transient_and_not_database_unavailable()
    {
        PostgresException exception = new("permission denied", "ERROR", "ERROR", "42501");

        Assert.False(DatabaseFailures.IsTransient(exception));
        Assert.True(DatabaseFailures.IsNonTransient(exception));
        Assert.Equal("42501", DatabaseFailures.SqlState(exception));
    }

    [Fact]
    public void Missing_relation_is_non_transient()
    {
        PostgresException exception = new("relation does not exist", "ERROR", "ERROR", "42P01");

        Assert.False(DatabaseFailures.IsTransient(exception));
        Assert.True(DatabaseFailures.IsNonTransient(exception));
    }

    [Theory]
    [InlineData("08006")]
    [InlineData("57P01")]
    [InlineData("53300")]
    public void Connection_class_and_shutdown_sqlstates_are_transient(string sqlState)
    {
        PostgresException exception = new("transient", "ERROR", "ERROR", sqlState);

        Assert.True(DatabaseFailures.IsTransient(exception));
        Assert.False(DatabaseFailures.IsNonTransient(exception));
    }
}
