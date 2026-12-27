using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NexoLaboral.Platform.Api.Security;

public static class ServiceTokenDefaults
{
    public const string AuthenticationScheme = "PlatformServiceToken";
}

public static class PlatformClaimTypes
{
    public const string AppKey = "platform:app_key";
    public const string TenantId = "platform:tenant_id";
    public const string Subject = "platform:subject";
    public const string Scope = "platform:scope";
    public const string TokenType = "platform:token_type";
    public const string TokenId = "platform:token_id";
}

public sealed class ServiceTokenOptions
{
    public Dictionary<string, string> Secrets { get; set; } = new(StringComparer.Ordinal);

    public int ClockSkewSeconds { get; set; } = 60;

    public int MaxLifetimeSeconds { get; set; } = 900;
}
