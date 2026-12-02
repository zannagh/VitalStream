# Build from the repository root:  docker build -f docker/Dockerfile -t vitalstream .
# Base images are pinned by digest; update tag and digest together. The SDK must stay in the band global.json allows.

# The output is portable IL, so the build always runs natively and the result works on every target architecture.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0.103-noble@sha256:e362a8dbcd691522456da26a5198b8f3ca1d7641c95624fadc5e3e82678bd08a AS build
ARG VERSION=0.0.1
# This SDK stops with "Illegal instruction" in arm64 Linux VMs on Apple silicon unless SVE is off. Build stage only;
# no effect on other processors.
ENV DOTNET_EnableArm64Sve=0
WORKDIR /source

# Restore in its own layer, strictly from the committed lock files.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig .stylecop.json ./
COPY src/VitalStream.Authentication/*.csproj src/VitalStream.Authentication/packages.lock.json src/VitalStream.Authentication/
COPY src/VitalStream.Contracts/*.csproj src/VitalStream.Contracts/packages.lock.json src/VitalStream.Contracts/
COPY src/VitalStream.Core/*.csproj src/VitalStream.Core/packages.lock.json src/VitalStream.Core/
COPY src/VitalStream.Crypto/*.csproj src/VitalStream.Crypto/packages.lock.json src/VitalStream.Crypto/
COPY src/VitalStream.Web/*.csproj src/VitalStream.Web/packages.lock.json src/VitalStream.Web/
RUN dotnet restore src/VitalStream.Web/VitalStream.Web.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/VitalStream.Web/VitalStream.Web.csproj -c Release --no-restore -o /app \
    -p:UseAppHost=false -p:Version="$VERSION" \
    && chmod -R a+rX,go-w /app \
    && mkdir /state

# Chiseled: no shell and no package manager. "extra" adds ICU and time zone data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:c8dd08a50d8ffd19bd8da72edee05a7ac15b486a5b1869cf46fdb370bf1fbc76
WORKDIR /app
# Owned by root, so the application user cannot change its own code; readable by everyone (the publish step sets the
# modes, because a checkout with a strict umask leaves the static web files unreadable for the application user).
COPY --from=build /app ./
# The data volume's mount point, for the setup token. A new named volume takes over its owner, the application user.
COPY --from=build --chown=$APP_UID:$APP_UID /state /var/lib/vitalstream

# No diagnostics pipe, debugger or crash dumps: a memory dump would contain whatever the process had decrypted.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS="8080;8081" \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_DbgEnableMiniDump=0

# A numeric user, so that orchestrators can verify the container does not run as root.
USER $APP_UID
# Only the public port is declared, so that "docker run -P" never publishes 8081, the internal health port.
EXPOSE 8080
ENTRYPOINT ["dotnet", "VitalStream.Web.dll"]
