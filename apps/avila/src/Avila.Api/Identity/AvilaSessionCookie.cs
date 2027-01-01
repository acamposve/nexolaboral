namespace Avila.Api.Identity;

/// <summary>
/// Single definition of the opaque Avila session cookie and its browser flags. The path is derived
/// from the public mount so the same session works behind <c>/avila</c> without widening the
/// cookie to unrelated platform routes.
/// </summary>
public static class AvilaSessionCookie
{
    public const string Name = "avila_session";

    public static CookieOptions CreateOptions(DateTimeOffset? expiresAt, string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Expires = expiresAt,
            Path = path,
        };
    }

    public static void Append(
        HttpContext context,
        string token,
        DateTimeOffset? expiresAt,
        string path)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Cookies.Append(
            Name,
            token,
            CreateOptions(expiresAt, path));
    }
}
