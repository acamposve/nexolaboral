# syntax=docker/dockerfile:1
#
# One image carries the API process and the one-shot EF migrator. Avila has no frontend yet, so
# there is no Node build stage.
#
# The build restores NexoLaboral.Entitlements.Client from GitHub Packages (nuget.config). The token
# is passed as a BuildKit secret and is never written to an image layer or build cache:
#   docker build --secret id=nuget_token,env=NUGET_TOKEN --file Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY nuget.config ./
COPY src/ src/

RUN --mount=type=secret,id=nuget_token \
    nuget_token="$(cat /run/secrets/nuget_token)" \
  && printf '<?xml version="1.0" encoding="utf-8"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />\n    <add key="nexolaboral-github" value="https://nuget.pkg.github.com/acamposve/index.json" />\n  </packageSources>\n  <packageSourceCredentials>\n    <nexolaboral-github>\n      <add key="Username" value="token" />\n      <add key="ClearTextPassword" value="%s" />\n    </nexolaboral-github>\n  </packageSourceCredentials>\n  <packageSourceMapping>\n    <packageSource key="nuget.org"><package pattern="*" /></packageSource>\n    <packageSource key="nexolaboral-github"><package pattern="NexoLaboral.*" /></packageSource>\n  </packageSourceMapping>\n</configuration>\n' "$nuget_token" \
    > /tmp/nuget.auth.config \
  && export NUGET_PACKAGES=/tmp/nuget-packages \
  && dotnet restore src/Avila.Api/Avila.Api.csproj --configfile /tmp/nuget.auth.config \
  && dotnet restore src/Avila.Migrator/Avila.Migrator.csproj --configfile /tmp/nuget.auth.config \
  && dotnet publish src/Avila.Api/Avila.Api.csproj --no-restore --configuration Release \
        --output /app/publish /p:UseAppHost=false \
  && dotnet publish src/Avila.Migrator/Avila.Migrator.csproj --no-restore --configuration Release \
        --output /app/publish /p:UseAppHost=false \
  && rm -f /tmp/nuget.auth.config

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_NOLOGO=1

COPY --from=build /app/publish ./

# The one-shot migrator applies these explicit grants after the migrations.
COPY deploy/sql/02-grant-app-roles.sql ./ops/postgres/grants.sql

USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "Avila.Api.dll"]
