# Runtime-only preparation; no secrets exist during any build stage.
FROM alpine:3.22 AS secret-preparation
COPY --chmod=0555 backend/scripts/prepare-container-secrets.sh /usr/local/bin/prepare-container-secrets.sh
ENTRYPOINT ["/bin/sh", "/usr/local/bin/prepare-container-secrets.sh"]

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj backend/VisorDatosSig.Api/
RUN dotnet restore backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj

COPY backend/VisorDatosSig.Api/ backend/VisorDatosSig.Api/
RUN dotnet publish backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
COPY ScriptDatabase/ /app/ScriptDatabase/
# Evidence photos: private to the API user (not served statically). The sig-evidence-data volume mounted here
# inherits this owner and mode when first created. Application files stay root-owned and read-only for the API.
RUN install -d -o 10001 -g 10001 -m 0750 /app/uploads /app/uploads/evidencias
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production
COPY --chmod=0555 backend/container-entrypoint.sh /app/container-entrypoint.sh
EXPOSE 8080
# Non-root. uid 10001 matches the owner that secret-preparation assigns to the mounted password files.
USER 10001:10001
ENTRYPOINT ["/bin/sh", "/app/container-entrypoint.sh"]
