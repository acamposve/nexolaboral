using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NexoLaboral.Platform.Api.Security;

public sealed record ServiceTokenValidationResult(
    bool IsValid,
    string? AppKey,
    Guid TenantId,
    string? TokenId,
    string? Error)
{
    public static ServiceTokenValidationResult Fail(string error) =>
        new(false, null, Guid.Empty, null, error);

    public static ServiceTokenValidationResult Success(
        string appKey,
        Guid tenantId,
        string? tokenId) =>
        new(true, appKey, tenantId, tokenId, null);
}

/// <summary>
/// F0 service-token bridge. This is not end-user authentication and is not the target identity
/// contract: ADR-001 targets OAuth2 client credentials through the platform's own OIDC provider.
/// The token is HMAC-SHA256 over a versioned, base64url-encoded JSON payload. The tenant and app
/// are read from the verified token, never from the request body.
/// </summary>
public static class ServiceTokenValidator
{
    private const int MaximumTokenLength = 4096;

    public static ServiceTokenValidationResult Validate(
        string token,
        ServiceTokenOptions options,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaximumTokenLength)
        {
            return ServiceTokenValidationResult.Fail("invalid_token_length");
        }

        string[] parts = token.Split('.');
        if (parts.Length != 3 || !string.Equals(parts[0], "v1", StringComparison.Ordinal))
        {
            return ServiceTokenValidationResult.Fail("invalid_token_format");
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Base64UrlDecode(parts[1]);
            signatureBytes = Base64UrlDecode(parts[2]);
        }
        catch (FormatException)
        {
            return ServiceTokenValidationResult.Fail("invalid_token_encoding");
        }

        string? appKey;
        string? tenantIdValue;
        long issuedAt;
        long expiresAt;
        string? tokenId;

        try
        {
            using JsonDocument document = JsonDocument.Parse(payloadBytes);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetRequiredString(root, "app", out appKey)
                || !TryGetRequiredString(root, "tid", out tenantIdValue)
                || !TryGetRequiredInt64(root, "iat", out issuedAt)
                || !TryGetRequiredInt64(root, "exp", out expiresAt))
            {
                return ServiceTokenValidationResult.Fail("invalid_token_payload");
            }

            tokenId = root.TryGetProperty("jti", out JsonElement jtiElement)
                && jtiElement.ValueKind == JsonValueKind.String
                ? jtiElement.GetString()
                : null;
        }
        catch (JsonException)
        {
            return ServiceTokenValidationResult.Fail("invalid_token_payload");
        }

        if (string.IsNullOrWhiteSpace(appKey)
            || options.Secrets is null
            || !options.Secrets.TryGetValue(appKey, out string? secret)
            || string.IsNullOrWhiteSpace(secret))
        {
            return ServiceTokenValidationResult.Fail("unknown_app");
        }

        byte[] expectedSignature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.ASCII.GetBytes($"v1.{parts[1]}"));

        if (expectedSignature.Length != signatureBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedSignature, signatureBytes))
        {
            return ServiceTokenValidationResult.Fail("invalid_token_signature");
        }

        long nowSeconds = now.ToUnixTimeSeconds();
        if (issuedAt > nowSeconds + options.ClockSkewSeconds)
        {
            return ServiceTokenValidationResult.Fail("token_issued_in_future");
        }

        if (expiresAt <= nowSeconds - options.ClockSkewSeconds)
        {
            return ServiceTokenValidationResult.Fail("token_expired");
        }

        if (expiresAt <= issuedAt)
        {
            return ServiceTokenValidationResult.Fail("invalid_token_lifetime");
        }

        if (expiresAt - issuedAt > options.MaxLifetimeSeconds + options.ClockSkewSeconds)
        {
            return ServiceTokenValidationResult.Fail("token_lifetime_too_long");
        }

        if (!Guid.TryParse(tenantIdValue, out Guid tenantId) || tenantId == Guid.Empty)
        {
            return ServiceTokenValidationResult.Fail("invalid_tenant");
        }

        return ServiceTokenValidationResult.Success(appKey, tenantId, tokenId);
    }

    internal static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        string normalized = value
            .Replace('-', '+')
            .Replace('_', '/');

        int padding = normalized.Length % 4;
        if (padding == 2)
        {
            normalized += "==";
        }
        else if (padding == 3)
        {
            normalized += "=";
        }

        return Convert.FromBase64String(normalized);
    }

    private static bool TryGetRequiredString(JsonElement root, string name, out string? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out JsonElement element)
            || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetRequiredInt64(JsonElement root, string name, out long value)
    {
        value = 0;
        return root.TryGetProperty(name, out JsonElement element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt64(out value);
    }
}
