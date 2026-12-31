namespace NexoLaboral.Platform.Api.Identity;

public sealed class OidcOptions
{
    public const string SectionName = "Platform:Oidc";

    /// <summary>
    /// Absolute public issuer URI. When omitted, OpenIddict derives it from the incoming request.
    /// Stage should set this so tokens do not depend on proxy headers.
    /// </summary>
    public string? Issuer { get; set; }

    /// <summary>
    /// Audience written into access tokens. Applications validate this as <c>Jwt:Audience</c>.
    /// </summary>
    public string Audience { get; set; } = "platform-api";

    /// <summary>
    /// Directory holding the persisted <c>signing.pem</c> and <c>encryption.pem</c> RSA keys. When
    /// omitted in Development, ephemeral keys are used. Other environments require a persisted
    /// directory (the existing DataProtection key-ring volume is the default).
    /// </summary>
    public string? KeyDirectory { get; set; }
}
