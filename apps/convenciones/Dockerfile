# syntax=docker/dockerfile:1
#
# One image carries both the API and the migrator: they share every dependency, and shipping one
# image means a deployment cannot run the schema of one build against the binary of another.
#
# The build needs a GitHub Packages token with read:packages to restore
# NexoLaboral.Entitlements.Client (nuget.config maps NexoLaboral.* to nuget.pkg.github.com).
# The token is passed as a BuildKit secret (never an ARG, never COPYed): it is mounted only for
# the duration of each RUN, so it never lands in an image layer or the build cache.
#   docker build --secret id=nuget_token,env=NUGET_TOKEN ...
# Local/stage usage is documented in docs/operations/platform-entitlements.md.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore inputs first so a source change does not invalidate the package layer.
COPY global.json Directory.Build.props Directory.Packages.props nuget.config ./
COPY src/ src/

# The mounted secret is read by a throwaway nuget.config that exists only inside this RUN; it
# mirrors the tracked source mapping and adds only the credentials, and nothing is persisted.
RUN --mount=type=secret,id=nuget_token \
    nuget_token="$(cat /run/secrets/nuget_token)" \
  && printf '<?xml version="1.0" encoding="utf-8"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />\n    <add key="nexolaboral-github" value="https://nuget.pkg.github.com/acamposve/index.json" />\n  </packageSources>\n  <packageSourceCredentials>\n    <nexolaboral-github>\n      <add key="Username" value="token" />\n      <add key="ClearTextPassword" value="%s" />\n    </nexolaboral-github>\n  </packageSourceCredentials>\n  <packageSourceMapping>\n    <packageSource key="nuget.org">\n      <package pattern="*" />\n    </packageSource>\n    <packageSource key="nexolaboral-github">\n      <package pattern="NexoLaboral.*" />\n    </packageSource>\n  </packageSourceMapping>\n</configuration>\n' "$nuget_token" \
    > /tmp/nuget.auth.config \
  && export NUGET_PACKAGES=/tmp/nuget-packages \
  && dotnet publish src/Convenciones.Api/Convenciones.Api.csproj \
        --configuration Release --output /app/publish /p:UseAppHost=false \
        --configfile /tmp/nuget.auth.config \
  && dotnet publish src/Convenciones.Migrator/Convenciones.Migrator.csproj \
        --configuration Release --output /app/publish /p:UseAppHost=false \
        --configfile /tmp/nuget.auth.config \
  && dotnet publish src/Convenciones.Worker/Convenciones.Worker.csproj \
        --configuration Release --output /app/publish /p:UseAppHost=false \
        --configfile /tmp/nuget.auth.config \
  && rm -f /tmp/nuget.auth.config

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_NOLOGO=1

COPY --from=build /app/publish ./

# The migrator applies these files, so the schema always matches the binary in the same image.
COPY supabase/migrations ./supabase/migrations
COPY supabase/seed.sql ./supabase/seed.sql

# The aspnet image defines APP_UID (1654); the process never runs as root.
USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "Convenciones.Api.dll"]
