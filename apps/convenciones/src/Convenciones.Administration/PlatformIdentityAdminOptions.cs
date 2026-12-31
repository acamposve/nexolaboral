namespace Convenciones.Administration;

/// <summary>
/// Configuration for the server-to-server platform identity admin client. The operator secret is a
/// high-privilege administrative credential and is supplied only by the API host's configuration;
/// when either the base URL or the secret is absent the invitation endpoint stays fail-closed.
/// </summary>
public sealed class PlatformIdentityAdminOptions
{
    public const string SectionName = "Platform:IdentityAdmin";

    public string? BaseUrl { get; set; }

    public string? OperatorSecret { get; set; }

    public string OperatorSubject { get; set; } = "convenciones-api";

    public string AppKey { get; set; } = "convenciones";

    public string RoleTemplate { get; set; } = "member";

    public int TimeoutSeconds { get; set; } = 10;

    public int TokenLifetimeSeconds { get; set; } = 300;

    public bool IsConfigured
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this.BaseUrl)
                || !Uri.TryCreate(this.BaseUrl, UriKind.Absolute, out Uri? baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)
                || string.IsNullOrWhiteSpace(this.OperatorSecret)
                || string.IsNullOrWhiteSpace(this.OperatorSubject)
                || string.IsNullOrWhiteSpace(this.AppKey)
                || string.IsNullOrWhiteSpace(this.RoleTemplate))
            {
                return false;
            }

            return true;
        }
    }

    public void Validate()
    {
        if (!this.IsConfigured)
        {
            throw new InvalidOperationException("Platform identity admin configuration is incomplete.");
        }

        if (this.OperatorSubject.Length > 200)
        {
            throw new InvalidOperationException("Platform identity admin operator subject is too long.");
        }

        if (this.AppKey.Length > 100 || !IsLowerSnake(this.AppKey, allowDash: true))
        {
            throw new InvalidOperationException("Platform identity admin app key is invalid.");
        }

        if (this.RoleTemplate.Length > 64 || !IsLowerSnake(this.RoleTemplate, allowDash: false))
        {
            throw new InvalidOperationException("Platform identity admin role template is invalid.");
        }

        if (this.TimeoutSeconds is < 1 or > 120)
        {
            throw new InvalidOperationException(
                "Platform identity admin timeout must be between 1 and 120 seconds.");
        }

        if (this.TokenLifetimeSeconds is < 1 or > 900)
        {
            throw new InvalidOperationException(
                "Platform identity admin token lifetime must be between 1 and 900 seconds.");
        }
    }

    private static bool IsLowerSnake(string value, bool allowDash) =>
        value.Length > 0
        && char.IsAsciiLetterLower(value[0])
        && value.Skip(1).All(character =>
            char.IsAsciiLetterLower(character)
            || char.IsAsciiDigit(character)
            || character == '_'
            || (allowDash && character == '-'));
}
