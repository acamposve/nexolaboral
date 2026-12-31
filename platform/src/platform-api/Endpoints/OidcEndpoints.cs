using System.Net;
using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

using NexoLaboral.Platform.Api.Identity;

using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;

using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class OidcEndpoints
{
    public static IEndpointRouteBuilder MapOidcEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync)
            .AllowAnonymous();
        endpoints.MapMethods("/oauth2/authorize", [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync)
            .AllowAnonymous();
        endpoints.MapMethods("/connect/logout", [HttpMethods.Get, HttpMethods.Post], LogoutAsync)
            .AllowAnonymous();
        endpoints.MapMethods("/oauth2/endsession", [HttpMethods.Get, HttpMethods.Post], LogoutAsync)
            .AllowAnonymous();
        endpoints.MapGet("/connect/userinfo", (Delegate)UserInfoAsync)
            .AllowAnonymous();
        endpoints.MapGet("/oauth2/userinfo", (Delegate)UserInfoAsync)
            .AllowAnonymous();
        endpoints.MapGet("/connect/login", LoginPage)
            .AllowAnonymous();
        endpoints.MapPost("/connect/login", LoginAsync)
            .AllowAnonymous();

        return endpoints;
    }

    private static async Task<IResult> AuthorizeAsync(
        HttpContext context,
        UserManager<PlatformUser> userManager,
        OidcClaimsService claimsService)
    {
        if (context.GetOpenIddictServerRequest() is null)
        {
            return Results.BadRequest();
        }

        AuthenticateResult authentication = await context
            .AuthenticateAsync(IdentityConstants.ApplicationScheme)
            .ConfigureAwait(false);

        if (!authentication.Succeeded || authentication.Principal is null)
        {
            AuthenticationProperties properties = new()
            {
                RedirectUri = context.Request.PathBase
                    + context.Request.Path
                    + context.Request.QueryString,
            };

            return Results.Challenge(properties, [IdentityConstants.ApplicationScheme]);
        }

        PlatformUser? user = await userManager.GetUserAsync(authentication.Principal).ConfigureAwait(false);
        if (user is null
            || !string.Equals(user.Status, PlatformUserStatuses.Active, StringComparison.Ordinal))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "The account is not active.");
        }

        var request = context.GetOpenIddictServerRequest()!;
        var principal = await claimsService
            .CreatePrincipalAsync(user, request.GetScopes(), context.RequestAborted)
            .ConfigureAwait(false);

        return Results.SignIn(
            principal,
            properties: null,
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> LoginPage(
        HttpContext context,
        IAntiforgery antiforgery,
        string? returnUrl)
    {
        returnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl;

        if (!IsLocalReturnUrl(returnUrl))
        {
            return Results.BadRequest();
        }

        AuthenticateResult authentication = await context
            .AuthenticateAsync(IdentityConstants.ApplicationScheme)
            .ConfigureAwait(false);
        if (authentication.Succeeded)
        {
            return Results.Redirect(returnUrl);
        }

        return RenderLoginPage(context, antiforgery, returnUrl, error: null);
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context,
        SignInManager<PlatformUser> signInManager,
        UserManager<PlatformUser> userManager,
        IAntiforgery antiforgery)
    {
        IFormCollection form;
        try
        {
            form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is InvalidDataException
                or AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        string email = form["email"].ToString().Trim();
        string password = form["password"].ToString();
        string returnUrl = form["returnUrl"].ToString();
        returnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl;

        if (!IsLocalReturnUrl(returnUrl))
        {
            return Results.BadRequest();
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return RenderLoginPage(
                context,
                antiforgery,
                returnUrl,
                "Introduzca su correo y contraseña.");
        }

        PlatformUser? user = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
        if (user is null
            || !string.Equals(user.Status, PlatformUserStatuses.Active, StringComparison.Ordinal))
        {
            return RenderLoginPage(
                context,
                antiforgery,
                returnUrl,
                "Correo o contraseña incorrectos.");
        }

        SignInResult result = await signInManager
            .PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return RenderLoginPage(
                context,
                antiforgery,
                returnUrl,
                "Correo o contraseña incorrectos.");
        }

        return Results.Redirect(returnUrl);
    }

    private static async Task<IResult> LogoutAsync(
        SignInManager<PlatformUser> signInManager)
    {
        await signInManager.SignOutAsync().ConfigureAwait(false);

        return Results.SignOut(
            properties: null,
            authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    private static async Task<IResult> UserInfoAsync(HttpContext context)
    {
        AuthenticateResult authentication = await context
            .AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .ConfigureAwait(false);

        if (!authentication.Succeeded || authentication.Principal is null)
        {
            return Results.Challenge(
                properties: null,
                authenticationSchemes: [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme]);
        }

        ClaimsPrincipal principal = authentication.Principal;
        if (!principal.HasScope(Scopes.OpenId))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "The access token does not grant the openid scope.",
                extensions: new Dictionary<string, object?> { ["code"] = "insufficient_scope" });
        }

        Dictionary<string, object?> response = [];
        AddSingle(principal, response, Claims.Subject, "sub");
        AddSingle(principal, response, Claims.Email, "email");
        AddSingle(principal, response, Claims.Name, "name");
        AddSingleOrArray(principal, response, Claims.Role, "role");
        AddSingleOrArray(principal, response, "tenant_id", "tenant_id");

        string? emailVerified = principal.FindFirst(Claims.EmailVerified)?.Value;
        if (emailVerified is not null)
        {
            response["email_verified"] = bool.TryParse(emailVerified, out bool parsed)
                ? parsed
                : emailVerified;
        }

        return Results.Json(response);
    }

    private static void AddSingle(
        ClaimsPrincipal principal,
        Dictionary<string, object?> response,
        string claimType,
        string responseName)
    {
        string? value = principal.FindFirst(claimType)?.Value;
        if (value is not null)
        {
            response[responseName] = value;
        }
    }

    private static void AddSingleOrArray(
        ClaimsPrincipal principal,
        Dictionary<string, object?> response,
        string claimType,
        string responseName)
    {
        string[] values = principal.FindAll(claimType)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (values.Length == 1)
        {
            response[responseName] = values[0];
        }
        else if (values.Length > 1)
        {
            response[responseName] = values;
        }
    }

    private static IResult RenderLoginPage(
        HttpContext context,
        IAntiforgery antiforgery,
        string? returnUrl,
        string? error)
    {
        context.Response.Headers.CacheControl = "no-store";

        AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);
        string encodedReturnUrl = WebUtility.HtmlEncode(returnUrl ?? "/");
        string encodedToken = WebUtility.HtmlEncode(tokens.RequestToken ?? string.Empty);
        string encodedError = WebUtility.HtmlEncode(error ?? string.Empty);

        StringBuilder html = new();
        html.AppendLine("<!doctype html>");
        html.AppendLine("<html lang=\"es\">");
        html.AppendLine("<head>");
        html.AppendLine("  <meta charset=\"utf-8\">");
        html.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine("  <title>NexoLaboral · Iniciar sesión</title>");
        html.AppendLine("</head>");
        html.AppendLine("<body>");
        html.AppendLine("  <main>");
        html.AppendLine("    <h1>NexoLaboral</h1>");
        html.AppendLine("    <p>Inicie sesión para continuar.</p>");
        if (!string.IsNullOrEmpty(encodedError))
        {
            html.Append("    <p role=\"alert\">").Append(encodedError).AppendLine("</p>");
        }

        html.AppendLine("    <form method=\"post\" action=\"/connect/login\">");
        html.Append("      <input type=\"hidden\" name=\"returnUrl\" value=\"")
            .Append(encodedReturnUrl)
            .AppendLine("\">");
        html.Append("      <input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"")
            .Append(encodedToken)
            .AppendLine("\">");
        html.AppendLine("      <label>Correo <input type=\"email\" name=\"email\" autocomplete=\"username\" required></label>");
        html.AppendLine("      <label>Contraseña <input type=\"password\" name=\"password\" autocomplete=\"current-password\" required></label>");
        html.AppendLine("      <button type=\"submit\">Iniciar sesión</button>");
        html.AppendLine("    </form>");
        html.AppendLine("  </main>");
        html.AppendLine("</body>");
        html.AppendLine("</html>");

        return Results.Content(html.ToString(), "text/html; charset=utf-8");
    }

    private static bool IsLocalReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl)
        && returnUrl[0] == '/'
        && (returnUrl.Length == 1 || (returnUrl[1] != '/' && returnUrl[1] != '\\'));
}
