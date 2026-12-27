using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexoLaboral.Platform.Api.Security;

/// <summary>Development/test helper for minting the F0.1 operator token. No secret is embedded.</summary>
public static class OperatorTokenIssuer
{
    public static string Issue(
        string subject,
        IReadOnlyCollection<string> scopes,
        string secret,
        DateTimeOffset now,
        TimeSpan lifetime,
        string? tokenId = null)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200)
        {
            throw new ArgumentException("A subject of at most 200 characters is required.", nameof(subject));
        }

        if (scopes.Count == 0 || scopes.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one non-blank scope is required.", nameof(scopes));
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new ArgumentException("A signing secret is required.", nameof(secret));
        }

        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Lifetime must be positive and at most 15 minutes.");
        }

        OperatorTokenPayload payload = new(
            subject,
            scopes.Distinct(StringComparer.Ordinal).ToArray(),
            now.ToUnixTimeSeconds(),
            now.Add(lifetime).ToUnixTimeSeconds(),
            tokenId ?? Guid.NewGuid().ToString("N"));

        string encodedPayload = ServiceTokenValidator.Base64UrlEncode(
            JsonSerializer.SerializeToUtf8Bytes(payload));

        string signingInput = $"op1.{encodedPayload}";
        byte[] signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.ASCII.GetBytes(signingInput));

        return $"{signingInput}.{ServiceTokenValidator.Base64UrlEncode(signature)}";
    }

    private sealed record OperatorTokenPayload(
        [property: JsonPropertyName("sub")] string Subject,
        [property: JsonPropertyName("scp")] string[] Scopes,
        [property: JsonPropertyName("iat")] long IssuedAt,
        [property: JsonPropertyName("exp")] long ExpiresAt,
        [property: JsonPropertyName("jti")] string TokenId);
}
