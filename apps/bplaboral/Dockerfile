# syntax=docker/dockerfile:1
#
# One image carries the web/API process and the one-shot EF migrator. The SPA is built in a
# Node stage and copied into Bplaboral.Web's web root by the existing MSBuild target, so no Node
# process runs in production.
#
# The build restores NexoLaboral.Entitlements.Client from GitHub Packages (nuget.config). The token
# is passed as a BuildKit secret and is never written to an image layer or build cache:
#   docker build --secret id=nuget_token,env=NUGET_TOKEN \
#     --build-arg VITE_OIDC_AUTHORITY=... --build-arg VITE_OIDC_CLIENT_ID=... \
#     --build-arg VITE_OIDC_REDIRECT_URI=... --file Dockerfile .

FROM node:26.15.0-bookworm-slim AS web-build
WORKDIR /web

COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci

COPY frontend/ ./

ARG VITE_BASE_PATH=/bplaboral/app/
ARG VITE_API_BASE_URL=/bplaboral
ARG VITE_OIDC_AUTHORITY
ARG VITE_OIDC_CLIENT_ID
ARG VITE_OIDC_REDIRECT_URI
ENV VITE_BASE_PATH=$VITE_BASE_PATH \
    VITE_API_BASE_URL=$VITE_API_BASE_URL \
    VITE_OIDC_AUTHORITY=$VITE_OIDC_AUTHORITY \
    VITE_OIDC_CLIENT_ID=$VITE_OIDC_CLIENT_ID \
    VITE_OIDC_REDIRECT_URI=$VITE_OIDC_REDIRECT_URI

RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props nuget.config ./
COPY src/ src/
COPY --from=web-build /web/dist ./frontend/dist

# The API contract is generated at build time in Debug only; the committed frontend/openapi.json
# is the source for the SPA types, so it is intentionally not regenerated inside the image.
RUN --mount=type=secret,id=nuget_token \
    nuget_token="$(cat /run/secrets/nuget_token)" \
  && printf '<?xml version="1.0" encoding="utf-8"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />\n    <add key="nexolaboral-github" value="https://nuget.pkg.github.com/acamposve/index.json" />\n  </packageSources>\n  <packageSourceCredentials>\n    <nexolaboral-github>\n      <add key="Username" value="token" />\n      <add key="ClearTextPassword" value="%s" />\n    </nexolaboral-github>\n  </packageSourceCredentials>\n  <packageSourceMapping>\n    <packageSource key="nuget.org"><package pattern="*" /></packageSource>\n    <packageSource key="nexolaboral-github"><package pattern="NexoLaboral.*" /></packageSource>\n  </packageSourceMapping>\n</configuration>\n' "$nuget_token" \
    > /tmp/nuget.auth.config \
  && export NUGET_PACKAGES=/tmp/nuget-packages \
  && dotnet restore src/Bplaboral.Web/Bplaboral.Web.csproj --locked-mode --configfile /tmp/nuget.auth.config \
  && dotnet restore src/Bplaboral.Migrator/Bplaboral.Migrator.csproj --locked-mode --configfile /tmp/nuget.auth.config \
  && dotnet publish src/Bplaboral.Web/Bplaboral.Web.csproj --no-restore --configuration Release \
        --output /app/publish /p:UseAppHost=false \
  && dotnet publish src/Bplaboral.Migrator/Bplaboral.Migrator.csproj --no-restore --configuration Release \
        --output /app/publish /p:UseAppHost=false \
  && test -f /app/publish/wwwroot/app/index.html \
  && rm -f /tmp/nuget.auth.config

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_NOLOGO=1

COPY --from=build /app/publish ./

# Named volumes are mounted here by deploy/docker-compose.yml. Create the mount points with the
# runtime user's ownership so the read-only root filesystem can still write keys and documents.
RUN mkdir -p /var/lib/bplaboral/keys /var/lib/bplaboral/documents \
  && chown -R $APP_UID:$APP_UID /var/lib/bplaboral

USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "Bplaboral.Web.dll"]
