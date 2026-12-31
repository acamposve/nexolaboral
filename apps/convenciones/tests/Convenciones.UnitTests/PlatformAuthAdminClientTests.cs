using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Convenciones.Administration;

using Shouldly;

using Xunit;

namespace Convenciones.UnitTests;

public sealed class PlatformAuthAdminClientTests
{
    private const string BaseUrl = "https://platform.example.test";
    private const string OperatorSecret = "synthetic-operator-secret";
    private const string OneTimeValue = "one-time-test-value";

    [Fact]
    public async Task Invitation_posts_the_company_mapping_and_returns_the_temporary_password()
    {
        Guid subject = Guid.NewGuid();
        Guid companyId = Guid.NewGuid();
        StubHandler handler = new(_ => Json(
            HttpStatusCode.Created,
            new
            {
                subject,
                email = "new@example.test",
                displayName = "New Person",
                status = "active",
                created = true,
                temporaryPassword = OneTimeValue,
                tenantId = Guid.NewGuid(),
                roleTemplate = "member",
                platformRoles = Array.Empty<string>(),
            }));
        PlatformAuthAdminClient client = Client(handler);

        AuthInvitation invitation = await client.InviteAsync(
            "new@example.test",
            "New Person",
            companyId,
            CancellationToken.None);

        invitation.Subject.ShouldBe(subject);
        invitation.Created.ShouldBeTrue();
        invitation.TemporaryPassword.ShouldBe(OneTimeValue);

        handler.Method.ShouldBe(HttpMethod.Post);
        handler.Uri.ShouldBe($"{BaseUrl}/v1/admin/users");
        handler.Authorization.ShouldNotBeNull();
        handler.Authorization!.Scheme.ShouldBe("Bearer");
        string? token = handler.Authorization.Parameter;
        token.ShouldNotBeNull();
        VerifyOperatorToken(token!);

        handler.Body.ShouldNotBeNull();
        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        body.RootElement.GetProperty("email").GetString().ShouldBe("new@example.test");
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("New Person");
        body.RootElement.GetProperty("appKey").GetString().ShouldBe("convenciones");
        body.RootElement.GetProperty("externalTenantRef").GetString().ShouldBe(companyId.ToString());
        body.RootElement.GetProperty("roleTemplate").GetString().ShouldBe("member");
    }

    [Fact]
    public async Task Existing_identity_is_returned_without_a_password_or_an_expected_email_error()
    {
        Guid subject = Guid.NewGuid();
        StubHandler handler = new(_ => Json(
            HttpStatusCode.OK,
            new
            {
                subject,
                created = false,
                temporaryPassword = (string?)null,
            }));
        PlatformAuthAdminClient client = Client(handler);

        AuthInvitation invitation = await client.InviteAsync(
            "existing@example.test",
            "Existing",
            Guid.NewGuid(),
            CancellationToken.None);

        invitation.Subject.ShouldBe(subject);
        invitation.Created.ShouldBeFalse();
        invitation.TemporaryPassword.ShouldBeNull();
    }

    [Fact]
    public async Task Duplicate_email_conflict_or_unavailable_service_uses_stable_codes()
    {
        StubHandler conflictHandler = new(_ => Json(
            HttpStatusCode.Conflict,
            new { code = "user_exists", detail = "duplicate" }));
        AuthAdminException conflict = await Should.ThrowAsync<AuthAdminException>(
            Client(conflictHandler).InviteAsync(
                "duplicate@example.test",
                "Duplicate",
                Guid.NewGuid(),
                CancellationToken.None));
        conflict.Code.ShouldBe(AuthAdminException.EmailExists);

        StubHandler outageHandler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        AuthAdminException outage = await Should.ThrowAsync<AuthAdminException>(
            Client(outageHandler).InviteAsync(
                "outage@example.test",
                "Outage",
                Guid.NewGuid(),
                CancellationToken.None));
        outage.Code.ShouldBe(AuthAdminException.ProviderUnavailable);
    }

    [Fact]
    public async Task Lookup_and_delete_use_the_platform_admin_routes()
    {
        Guid subject = Guid.NewGuid();
        StubHandler lookupHandler = new(_ => Json(
            HttpStatusCode.OK,
            new { subject, memberships = Array.Empty<object>(), platformRoles = Array.Empty<string>() }));

        Guid? found = await Client(lookupHandler).FindSubjectByEmailAsync(
            "found@example.test",
            CancellationToken.None);

        found.ShouldBe(subject);
        lookupHandler.Method.ShouldBe(HttpMethod.Get);
        lookupHandler.Uri.ShouldBe(
            $"{BaseUrl}/v1/admin/users/by-email?email=found%40example.test");

        StubHandler notFoundHandler = new(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        (await Client(notFoundHandler).FindSubjectByEmailAsync(
            "missing@example.test",
            CancellationToken.None)).ShouldBeNull();

        StubHandler deleteHandler = new(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        await Client(deleteHandler).DeleteAsync(subject, CancellationToken.None);
        deleteHandler.Method.ShouldBe(HttpMethod.Delete);
        deleteHandler.Uri.ShouldBe($"{BaseUrl}/v1/admin/users/{subject}");
    }

    [Fact]
    public async Task Unconfigured_client_fails_with_not_configured_before_network_access()
    {
        StubHandler handler = new(_ => throw new InvalidOperationException("network must not be used"));
        PlatformAuthAdminClient client = new(
            new HttpClient(handler),
            new PlatformIdentityAdminOptions
            {
                BaseUrl = BaseUrl,
                OperatorSecret = null,
            });

        AuthAdminException exception = await Should.ThrowAsync<AuthAdminException>(
            client.InviteAsync(
                "unconfigured@example.test",
                "Unconfigured",
                Guid.NewGuid(),
                CancellationToken.None));

        exception.Code.ShouldBe(AuthAdminException.NotConfigured);
        handler.Requests.ShouldBe(0);
    }

    private static PlatformAuthAdminClient Client(StubHandler handler) =>
        new(
            new HttpClient(handler),
            new PlatformIdentityAdminOptions
            {
                BaseUrl = BaseUrl,
                OperatorSecret = OperatorSecret,
                OperatorSubject = "convenciones-api",
                AppKey = "convenciones",
                RoleTemplate = "member",
            });

    private static void VerifyOperatorToken(string token)
    {
        string[] parts = token.Split('.');
        parts.Length.ShouldBe(3);
        parts[0].ShouldBe("op1");

        byte[] expectedSignature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(OperatorSecret),
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
        parts[2].ShouldBe(Base64UrlEncode(expectedSignature));

        using JsonDocument payload = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        payload.RootElement.GetProperty("sub").GetString().ShouldBe("convenciones-api");
        payload.RootElement.GetProperty("scp")
            .EnumerateArray()
            .Select(scope => scope.GetString())
            .ShouldContain("platform.admin");
        payload.RootElement.GetProperty("exp").GetInt64()
            .ShouldBeGreaterThan(payload.RootElement.GetProperty("iat").GetInt64());
    }

    private static byte[] Base64UrlDecode(string value)
    {
        string base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
        return Convert.FromBase64String(base64);
    }

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(value),
                Encoding.UTF8,
                "application/json"),
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        public HttpMethod? Method { get; private set; }

        public string? Uri { get; private set; }

        public AuthenticationHeaderValue? Authorization { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            this.Requests++;
            this.Method = request.Method;
            this.Uri = request.RequestUri?.ToString();
            this.Authorization = request.Headers.Authorization;
            this.Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }
}
