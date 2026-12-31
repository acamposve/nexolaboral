using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Convenciones.Administration;

/// <summary>
/// Calls the platform admin API to provision an OIDC identity. It mints the short-lived
/// <c>op1.*</c> operator token from the configured shared secret; the token and the secret are never
/// logged or returned to the application caller.
/// </summary>
public sealed class PlatformAuthAdminClient : IAuthAdminClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient httpClient;
    private readonly PlatformIdentityAdminOptions options;
    private readonly TimeProvider timeProvider;

    public PlatformAuthAdminClient(
        HttpClient httpClient,
        PlatformIdentityAdminOptions options,
        TimeProvider? timeProvider = null)
    {
        this.httpClient = httpClient;
        this.options = options;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = this.CreateRequest(
            HttpMethod.Post,
            "v1/admin/users",
            new ProvisionRequest(
                email,
                displayName,
                this.options.AppKey,
                companyId.ToString(),
                this.options.RoleTemplate));

        using HttpResponseMessage response = await this.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            string? code = await ReadProblemCodeAsync(response, cancellationToken).ConfigureAwait(false);
            if (code is "email_exists" or "user_exists")
            {
                throw new AuthAdminException(
                    AuthAdminException.EmailExists,
                    "The identity provider already has an account for that email.");
            }

            throw Unavailable();
        }

        if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.OK))
        {
            throw Unavailable();
        }

        ProvisionResponse? provisioned = await ReadJsonAsync<ProvisionResponse>(
            response,
            cancellationToken).ConfigureAwait(false);

        if (provisioned is null || provisioned.Subject == Guid.Empty)
        {
            throw Unavailable();
        }

        if (provisioned.Created && string.IsNullOrWhiteSpace(provisioned.TemporaryPassword))
        {
            throw Unavailable();
        }

        return new AuthInvitation(
            provisioned.Subject,
            provisioned.Created,
            provisioned.Created ? provisioned.TemporaryPassword : null);
    }

    public async Task<Guid?> FindSubjectByEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = this.CreateRequest(
            HttpMethod.Get,
            $"v1/admin/users/by-email?email={Uri.EscapeDataString(email)}");
        using HttpResponseMessage response = await this.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw Unavailable();
        }

        LookupResponse? lookup = await ReadJsonAsync<LookupResponse>(
            response,
            cancellationToken).ConfigureAwait(false);

        if (lookup is null || lookup.Subject == Guid.Empty)
        {
            throw Unavailable();
        }

        return lookup.Subject;
    }

    public async Task DeleteAsync(Guid subject, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = this.CreateRequest(
            HttpMethod.Delete,
            $"v1/admin/users/{subject}");
        using HttpResponseMessage response = await this.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound)
        {
            return;
        }

        throw Unavailable();
    }

    /// <summary>Builds the platform operator token; exposed internally so protocol tests can inspect it.</summary>
    internal string CreateOperatorToken()
    {
        DateTimeOffset now = this.timeProvider.GetUtcNow();
        long issuedAt = now.ToUnixTimeSeconds();
        long expiresAt = now.AddSeconds(this.options.TokenLifetimeSeconds).ToUnixTimeSeconds();
        OperatorTokenPayload payload = new(
            this.options.OperatorSubject,
            ["platform.admin"],
            issuedAt,
            expiresAt,
            Guid.NewGuid().ToString("N"));

        string encodedPayload = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions));
        string signingInput = $"op1.{encodedPayload}";
        byte[] signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(this.options.OperatorSecret!),
            Encoding.ASCII.GetBytes(signingInput));

        return $"{signingInput}.{Base64UrlEncode(signature)}";
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUri, object? body = null)
    {
        if (!this.options.IsConfigured)
        {
            throw new AuthAdminException(
                AuthAdminException.NotConfigured,
                "The platform identity admin API is not configured in this deployment.");
        }

        HttpRequestMessage request = new(method, this.BuildUri(relativeUri))
        {
            Content = body is null ? null : JsonContent.Create(body, options: JsonOptions),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            this.CreateOperatorToken());
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private Uri BuildUri(string relativeUri)
    {
        Uri baseUri = new(this.options.BaseUrl!.TrimEnd('/') + "/", UriKind.Absolute);
        return new Uri(baseUri, relativeUri);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await this.httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unavailable();
        }
        catch (HttpRequestException exception)
        {
            throw new AuthAdminException(
                AuthAdminException.ProviderUnavailable,
                "The platform identity service is unavailable.",
                exception);
        }
    }

    private static async Task<string?> ReadProblemCodeAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement.TryGetProperty("code", out JsonElement code)
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<T?> ReadJsonAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await response.Content
                .ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw Unavailable();
        }
    }

    private static AuthAdminException Unavailable() =>
        new(
            AuthAdminException.ProviderUnavailable,
            "The platform identity service did not accept the request.");

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private sealed record ProvisionRequest(
        string Email,
        string? DisplayName,
        string AppKey,
        string ExternalTenantRef,
        string RoleTemplate);

    private sealed record ProvisionResponse(
        Guid Subject,
        bool Created,
        string? TemporaryPassword);

    private sealed record LookupResponse(Guid Subject);

    private sealed record OperatorTokenPayload(
        [property: JsonPropertyName("sub")] string Subject,
        [property: JsonPropertyName("scp")] IReadOnlyList<string> Scopes,
        [property: JsonPropertyName("iat")] long IssuedAt,
        [property: JsonPropertyName("exp")] long ExpiresAt,
        [property: JsonPropertyName("jti")] string TokenId);
}
