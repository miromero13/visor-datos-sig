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
RUN mkdir -p /app/uploads/evidencias && chmod -R 777 /app/uploads
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production
COPY --chmod=0555 backend/container-entrypoint.sh /app/container-entrypoint.sh
EXPOSE 8080
ENTRYPOINT ["/bin/sh", "/app/container-entrypoint.sh"]
