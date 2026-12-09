# Runtime-only preparation; no secrets exist during any build stage.
FROM alpine:3.22 AS secret-preparation
COPY --chmod=0555 backend/scripts/prepare-container-secrets.sh /usr/local/bin/prepare-container-secrets.sh
ENTRYPOINT ["/bin/sh", "/usr/local/bin/prepare-container-secrets.sh"]

# alerta-core (Rust) for linux-x64: libalerta_ffi.so, loaded by the API through P/Invoke (D43, PT-16).
# Pinned Rust toolchain: the rustc the engine is developed and tested with (1.100.1; engine/Cargo.toml asks for
# rust-version >= 1.90). Same image as the wasm stage of frontend/Dockerfile. The build uses the committed Cargo.lock.
FROM rust:1.100.1-bookworm AS native
WORKDIR /src/engine
COPY engine/ ./
RUN cargo build --release --locked -p alerta-ffi

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj backend/VisorDatosSig.Api/
COPY engine/bindings/dotnet/AlertaCore/AlertaCore.csproj engine/bindings/dotnet/AlertaCore/
COPY engine/bindings/dotnet/AlertaCore.Native/AlertaCore.Native.csproj engine/bindings/dotnet/AlertaCore.Native/
RUN dotnet restore backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj

COPY engine/bindings/dotnet/AlertaCore/ engine/bindings/dotnet/AlertaCore/
COPY engine/bindings/dotnet/AlertaCore.Native/ engine/bindings/dotnet/AlertaCore.Native/
COPY --from=native /src/engine/target/release/libalerta_ffi.so /native/libalerta_ffi.so
COPY backend/VisorDatosSig.Api/ backend/VisorDatosSig.Api/
# AlertaNativeDir makes AlertaCore.Native copy libalerta_ffi.so next to VisorDatosSig.Api.dll.
RUN dotnet publish backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false \
    /p:AlertaNativeDir=/native/ \
 && test -f /app/publish/libalerta_ffi.so

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
COPY ScriptDatabase/ /app/ScriptDatabase/
# Evidence photos: private to the API user (not served statically). The sig-evidence-data volume mounted here
# inherits this owner and mode when first created. Application files stay root-owned and read-only for the API.
# Alerta Cruceña photos (incident reports and crew executions, Incidentes__FotosPath): same rule, volume
# alerta-fotos-data. The retention job deletes them after 90 days (plan §14.2).
RUN install -d -o 10001 -g 10001 -m 0750 /app/uploads /app/uploads/evidencias /app/uploads/incidentes
# Published road graph files (ArchivosGrafo.Ruta, by file name): a read-only volume for the API, filled by the
# operator: alerta-build writes the file there before --load-db marks it current (scripts/ops/alerta-build-en-red.sh).
# Root-owned and world-readable; the API only reads them and checks the SHA-256.
RUN install -d -m 0755 /app/grafo
# Firebase service-account file (Fcm__CredentialsFile): the alerta-fcm-data volume, read-only for the API. The
# operator copies the JSON there with owner 10001 and mode 0400; the image never contains it.
RUN install -d -m 0755 /app/fcm
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Ruteo__DirectorioGrafo=/app/grafo
COPY --chmod=0555 backend/container-entrypoint.sh /app/container-entrypoint.sh
EXPOSE 8080
# Non-root. uid 10001 matches the owner that secret-preparation assigns to the mounted password files.
USER 10001:10001
ENTRYPOINT ["/bin/sh", "/app/container-entrypoint.sh"]
