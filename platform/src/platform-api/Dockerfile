# syntax=docker/dockerfile:1
#
# Built from the repository root so Directory.Build.props is part of the reproducible build:
#   docker build -f src/platform-api/Dockerfile -t nexolaboral-platform-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props ./
COPY src/platform-api/NexoLaboral.Platform.Api.csproj src/platform-api/

RUN dotnet restore src/platform-api/NexoLaboral.Platform.Api.csproj

COPY src/platform-api/ src/platform-api/

RUN dotnet publish src/platform-api/NexoLaboral.Platform.Api.csproj \
        --configuration Release \
        --output /app/publish \
        /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_NOLOGO=1

COPY --from=build /app/publish ./

# Normalize permissions: the published files are copied as root and may inherit restrictive
# modes from the build context; the non-root runtime user must be able to read them.
RUN chmod -R a+rX /app

# Persistent DataProtection key ring. A named volume mounted here inherits this ownership.
RUN mkdir -p /var/lib/nexolaboral-platform/keys \
    && chown "$APP_UID" /var/lib/nexolaboral-platform/keys \
    && chmod 700 /var/lib/nexolaboral-platform/keys

# The aspnet image defines APP_UID; the process never runs as root.
USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "NexoLaboral.Platform.Api.dll"]
