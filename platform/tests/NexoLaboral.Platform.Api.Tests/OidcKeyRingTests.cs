using NexoLaboral.Platform.Api.Identity;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class OidcKeyRingTests
{
    [Fact]
    public void LoadOrCreate_persists_and_reuses_the_same_keys()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"platform-oidc-keys-{Guid.NewGuid():N}");

        try
        {
            OidcKeyRing first = OidcKeyRing.LoadOrCreate(directory);
            string? signingKeyId = first.SigningKey.KeyId;
            string? encryptionKeyId = first.EncryptionKey.KeyId;
            first.Dispose();

            Assert.NotNull(signingKeyId);
            Assert.NotNull(encryptionKeyId);
            Assert.True(File.Exists(Path.Combine(directory, "signing.pem")));
            Assert.True(File.Exists(Path.Combine(directory, "encryption.pem")));

            using OidcKeyRing reloaded = OidcKeyRing.LoadOrCreate(directory);
            Assert.Equal(signingKeyId, reloaded.SigningKey.KeyId);
            Assert.Equal(encryptionKeyId, reloaded.EncryptionKey.KeyId);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
