using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NexoLaboral.Platform.Api.Security;

public sealed record OperatorTokenValidationResult(
    bool IsValid,
    string? Subject,
    IReadOnlyList<string> Scopes,
    string? TokenId,
    string? Error)
{
    public static OperatorTokenValidationResult Fail(string error) =>
        new(false, null, Array.Empty<string>(), null, error);

    public static OperatorTokenValidationResult Success(
        string subject,
        IReadOnlyList<string> scopes,
        string? tokenId) =>
        new(true, subject, scopes, tokenId, null);
}

/// <summary>
/// F0.1 temporary operator bridge. This is not end-user authentication and not the target OIDC
/// contract. It is used only until ADR-001's own OIDC provider issues scoped operator tokens.
/// </summary>
public static class OperatorTokenValidator
{
    private const int MaximumTokenLength = 4096;
    private const int MaximumScopes = 32;
    private const int MaximumScopeLength = 100;

    public static OperatorTokenValidationResult Validate(
        string token,
        OperatorTokenOptions options,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaximumTokenLength)
        {
            return OperatorTokenValidationResult.Fail("invalid_token_length");
        }

        string[] parts = token.Split('.');
        if (parts.Length != 3 || !string.Equals(parts[0], "op1", StringComparison.Ordinal))
        {
            return OperatorTokenValidationResult.Fail("invalid_token_format");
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
            return OperatorTokenValidationResult.Fail("invalid_token_encoding");
        }

        string? subject;
        List<string> scopes;
        long issuedAt;
        long expiresAt;
        string? tokenId;

        try
        {
            using JsonDocument document = JsonDocument.Parse(payloadBytes);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetRequiredString(root, "sub", out subject)
                || !TryGetRequiredInt64(root, "iat", out issuedAt)
                || !TryGetRequiredInt64(root, "exp", out expiresAt)
                || !TryGetScopes(root, out scopes))
            {
                return OperatorTokenValidationResult.Fail("invalid_token_payload");
            }

            tokenId = root.TryGetProperty("jti", out JsonElement jtiElement)
                && jtiElement.ValueKind == JsonValueKind.String
                ? jtiElement.GetString()
                : null;
        }
        catch (JsonException)
        {
            return OperatorTokenValidationResult.Fail("invalid_token_payload");
        }

        if (string.IsNullOrWhiteSpace(subject)
            || subject.Length > 200
            || string.IsNullOrWhiteSpace(options.Secret))
        {
            return OperatorTokenValidationResult.Fail("invalid_operator_configuration");
        }

        byte[] expectedSignature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(options.Secret),
            Encoding.ASCII.GetBytes($"op1.{parts[1]}"));

        if (expectedSignature.Length != signatureBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedSignature, signatureBytes))
        {
            return OperatorTokenValidationResult.Fail("invalid_token_signature");
        }

        long nowSeconds = now.ToUnixTimeSeconds();
        if (issuedAt > nowSeconds + options.ClockSkewSeconds)
        {
            return OperatorTokenValidationResult.Fail("token_issued_in_future");
        }

        if (expiresAt <= nowSeconds - options.ClockSkewSeconds)
        {
            return OperatorTokenValidationResult.Fail("token_expired");
        }

        if (expiresAt <= issuedAt)
        {
            return OperatorTokenValidationResult.Fail("invalid_token_lifetime");
        }

        if (expiresAt - issuedAt > options.MaxLifetimeSeconds + options.ClockSkewSeconds)
        {
            return OperatorTokenValidationResult.Fail("token_lifetime_too_long");
        }

        return OperatorTokenValidationResult.Success(subject, scopes, tokenId);
    }

    internal static byte[] Base64UrlDecode(string value)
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

    private static bool TryGetScopes(JsonElement root, out List<string> scopes)
    {
        scopes = [];

        if (!root.TryGetProperty("scp", out JsonElement element)
            || element.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            string? scope = item.GetString();
            if (string.IsNullOrWhiteSpace(scope)
                || scope.Length > MaximumScopeLength
                || scopes.Contains(scope, StringComparer.Ordinal))
            {
                return false;
            }

            scopes.Add(scope);
            if (scopes.Count > MaximumScopes)
            {
                return false;
            }
        }

        return scopes.Count > 0;
    }
}
