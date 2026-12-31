using System.Security.Cryptography;

using Microsoft.IdentityModel.Tokens;

namespace NexoLaboral.Platform.Api.Identity;

/// <summary>
/// Loads or creates the RSA keys used to sign and encrypt OIDC artifacts. The keys are persisted as
/// PEM files in a mounted volume and are never embedded in configuration, source or images.
/// </summary>
public sealed class OidcKeyRing : IDisposable
{
    private const string SigningFileName = "signing.pem";
    private const string EncryptionFileName = "encryption.pem";

    private readonly RSA signingRsa;
    private readonly RSA encryptionRsa;

    private OidcKeyRing(RSA signingRsa, RSA encryptionRsa)
    {
        this.signingRsa = signingRsa;
        this.encryptionRsa = encryptionRsa;
        this.SigningKey = CreateSecurityKey(signingRsa, "signing");
        this.EncryptionKey = CreateSecurityKey(encryptionRsa, "encryption");
    }

    public RsaSecurityKey SigningKey { get; }

    public RsaSecurityKey EncryptionKey { get; }

    public static OidcKeyRing Ephemeral() =>
        new(RSA.Create(2048), RSA.Create(2048));

    public static OidcKeyRing LoadOrCreate(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        Directory.CreateDirectory(directory);

        string signingPath = Path.Combine(directory, SigningFileName);
        string encryptionPath = Path.Combine(directory, EncryptionFileName);

        RSA signing = LoadOrCreateRsa(signingPath);
        RSA encryption = LoadOrCreateRsa(encryptionPath);

        return new OidcKeyRing(signing, encryption);
    }

    public void Dispose()
    {
        this.signingRsa.Dispose();
        this.encryptionRsa.Dispose();
    }

    private static RSA LoadOrCreateRsa(string path)
    {
        if (File.Exists(path))
        {
            RSA existing = RSA.Create();
            existing.ImportFromPem(File.ReadAllText(path));
            return existing;
        }

        RSA created = RSA.Create(2048);
        File.WriteAllText(path, created.ExportPkcs8PrivateKeyPem());

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return created;
    }

    private static RsaSecurityKey CreateSecurityKey(RSA rsa, string purpose)
    {
        byte[] publicKey = rsa.ExportSubjectPublicKeyInfo();
        string keyId = Convert.ToBase64String(SHA256.HashData(publicKey))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        return new RsaSecurityKey(rsa)
        {
            KeyId = $"{purpose}-{keyId}",
            CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
        };
    }
}
