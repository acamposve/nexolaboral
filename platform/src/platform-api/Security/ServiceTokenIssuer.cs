using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexoLaboral.Platform.Api.Security;

/// <summary>Development/test helper for minting the F0 service token. No secrets are embedded.</summary>
public static class ServiceTokenIssuer
{
    public static string Issue(
        string appKey,
        Guid tenantId,
        string secret,
        DateTimeOffset now,
        TimeSpan lifetime,
        string? tokenId = null)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            throw new ArgumentException("An app key is required.", nameof(appKey));
        }

        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty tenant id is required.", nameof(tenantId));
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new ArgumentException("A signing secret is required.", nameof(secret));
        }

        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Lifetime must be positive and at most 15 minutes.");
        }

        ServiceTokenPayload payload = new(
            appKey,
            tenantId.ToString(),
            now.ToUnixTimeSeconds(),
            now.Add(lifetime).ToUnixTimeSeconds(),
            tokenId ?? Guid.NewGuid().ToString("N"));

        string encodedPayload = ServiceTokenValidator.Base64UrlEncode(
            JsonSerializer.SerializeToUtf8Bytes(payload));

        string signingInput = $"v1.{encodedPayload}";
        byte[] signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.ASCII.GetBytes(signingInput));

        return $"{signingInput}.{ServiceTokenValidator.Base64UrlEncode(signature)}";
    }

    private sealed record ServiceTokenPayload(
        [property: JsonPropertyName("app")] string App,
        [property: JsonPropertyName("tid")] string TenantId,
        [property: JsonPropertyName("iat")] long IssuedAt,
        [property: JsonPropertyName("exp")] long ExpiresAt,
        [property: JsonPropertyName("jti")] string TokenId);
}
