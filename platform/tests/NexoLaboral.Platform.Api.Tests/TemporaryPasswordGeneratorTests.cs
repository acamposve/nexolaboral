using NexoLaboral.Platform.Api.Identity;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class TemporaryPasswordGeneratorTests
{
    [Fact]
    public void Generated_password_satisfies_the_identity_policy()
    {
        string password = TemporaryPasswordGenerator.Generate();

        Assert.Equal(20, password.Length);
        Assert.Contains(password, char.IsUpper);
        Assert.Contains(password, char.IsLower);
        Assert.Contains(password, char.IsDigit);
        Assert.Contains(password, character => !char.IsLetterOrDigit(character));
        Assert.DoesNotContain(password, char.IsWhiteSpace);
    }

    [Fact]
    public void Generated_passwords_are_not_constant()
    {
        string first = TemporaryPasswordGenerator.Generate();
        string second = TemporaryPasswordGenerator.Generate();

        Assert.NotEqual(first, second);
    }
}
