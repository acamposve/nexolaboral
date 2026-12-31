using OpenIddict.EntityFrameworkCore.Models;

namespace NexoLaboral.Platform.Api.Identity;

public sealed class PlatformOidcApplication
    : OpenIddictEntityFrameworkCoreApplication<Guid, PlatformOidcAuthorization, PlatformOidcToken>
{
}

public sealed class PlatformOidcAuthorization
    : OpenIddictEntityFrameworkCoreAuthorization<Guid, PlatformOidcApplication, PlatformOidcToken>
{
}

public sealed class PlatformOidcScope : OpenIddictEntityFrameworkCoreScope<Guid>
{
}

public sealed class PlatformOidcToken
    : OpenIddictEntityFrameworkCoreToken<Guid, PlatformOidcApplication, PlatformOidcAuthorization>
{
}
