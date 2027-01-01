namespace Bplaboral.Web.Security;

/// <summary>
/// Platform OIDC provider configuration. The API only validates access tokens and resolves the
/// platform subject to a local account; the SPA performs the Authorization Code + PKCE flow.
/// </summary>
public sealed class PlatformOidcOptions
{
    public const string SectionName = "Platform:Oidc";

    public bool Enabled { get; set; }

    public string? Authority { get; set; }

    public string? Issuer { get; set; }

    public string? Audience { get; set; } = "platform-api";

    public string? MetadataAddress { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>
    /// When true, a first sign-in with a verified e-mail may link an existing local account by
    /// e-mail. Set false to require the link to be provisioned out of band.
    /// </summary>
    public bool LinkByEmail { get; set; } = true;
}

public static class PlatformOidcDefaults
{
    public const string SchemeName = "PlatformOidc";
    public const string PolicySchemeName = "Bplaboral";
    public const string IncompleteConfiguration = "CONFIG_OIDC_INCOMPLETE";
}