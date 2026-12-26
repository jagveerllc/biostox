# syntax=docker/dockerfile:1
#
# Biostox backend: ASP.NET Core API and background worker in one image.
#
#   docker build -f docker/backend.Dockerfile -t biostox-backend .
#
# Build from the repository root. The process role is chosen at runtime with
# App__Role=api (default), worker (ingestion) or all.
# All roles listen on 8080 for health checks.


# Use the same locked portable framework-dependent build for every runtime image.
# The target runtime selects the appropriate native assets.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

# Restore in its own layer, so it is reused until a project file changes.
# The wildcards make solution-level files optional.
COPY backend/*.slnx backend/*.props backend/*.targets backend/global.jso[n] ./
COPY backend/NuGet.Config ./
COPY backend/vendor/ vendor/
COPY backend/Biostox.Domain/*.csproj backend/Biostox.Domain/packages.lock.json Biostox.Domain/
COPY backend/Biostox.Application/*.csproj backend/Biostox.Application/packages.lock.json Biostox.Application/
COPY backend/Biostox.Infrastructure/*.csproj backend/Biostox.Infrastructure/packages.lock.json Biostox.Infrastructure/
COPY backend/Biostox.Api/*.csproj backend/Biostox.Api/packages.lock.json Biostox.Api/
RUN dotnet restore Biostox.Api/Biostox.Api.csproj --locked-mode

COPY backend/ ./
# The Docker SDK stage flattens backend/ into /src, so the project's embedded
# ../../catalog resources resolve to /catalog in this layout.
COPY catalog/discovery/ /catalog/discovery/
COPY catalog/browse/collection.json /catalog/browse/collection.json
COPY catalog/browse/biodev.json /catalog/browse/biodev.json
COPY catalog/browse/biotools-edam.json /catalog/browse/biotools-edam.json
COPY catalog/browse/tags.json /catalog/browse/tags.json
COPY catalog/names/ /catalog/names/
COPY catalog/research/ /catalog/research/
COPY catalog/gazetteer/us-places.csv /catalog/gazetteer/us-places.csv
# Declared here, not earlier: every RUN after an ARG depends on its value, so
# a new version would otherwise invalidate the cached restore.
ARG VERSION=0.0.0-dev
RUN dotnet publish Biostox.Api/Biostox.Api.csproj \
      --configuration Release \
      --self-contained false \
      --no-restore \
      --output /app \
      -p:UseAppHost=false \
      -p:Version="$VERSION" \
      -p:InformationalVersion="$VERSION" \
      -p:IncludeSourceRevisionInInformationalVersion=false


FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS runtime

ARG VERSION=0.0.0-dev
ARG REVISION=""
LABEL org.opencontainers.image.title="biostox-backend" \
      org.opencontainers.image.description="Biostox API and background worker" \
      org.opencontainers.image.source="https://github.com/jagveerllc/biostox" \
      org.opencontainers.image.url="https://github.com/jagveerllc/biostox" \
      org.opencontainers.image.documentation="https://github.com/jagveerllc/biostox/tree/main/docs" \
      org.opencontainers.image.licenses="AGPL-3.0-only" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}"

WORKDIR /app
COPY --from=build --link /app ./

# ASPNETCORE_HTTP_PORTS=8080 comes from the base image. Optional settings are
# read from /app/config/appsettings.extra.json (the Helm chart mounts it).
ENV App__Role=api

# Non-root user provided by the base image (uid 1654).
USER $APP_UID
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --start-interval=2s --retries=3 \
  CMD ["dotnet", "Biostox.Api.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "Biostox.Api.dll"]
