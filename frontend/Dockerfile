# syntax=docker/dockerfile:1
# Build context: the REPOSITORY ROOT (the WebAssembly package of the Mesa de escenarios is built from engine/).
#   docker build -f frontend/Dockerfile .
# The context is filtered by frontend/Dockerfile.dockerignore (BuildKit), not by the root .dockerignore.

# alerta-core in WebAssembly (engine/alerta-wasm, wasm-pack --target web); same pinned Rust image as the backend
# native stage (rustc 1.100.1) and the same wasm-pack as CI (0.15.1).
FROM rust:1.100.1-bookworm AS wasm
ARG WASM_PACK_VERSION=0.15.1
RUN rustup target add wasm32-unknown-unknown \
 && cargo install wasm-pack --version "$WASM_PACK_VERSION" --locked
WORKDIR /src/engine
COPY engine/ ./
RUN cd alerta-wasm && wasm-pack build --release --target web --out-dir pkg -- --locked

FROM node:24-alpine AS build
WORKDIR /app/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/index.html frontend/tsconfig.json frontend/vite.config.ts ./
COPY frontend/scripts ./scripts
COPY frontend/src ./src
# Same relative layout as the repository: vite.config.ts and tsconfig.json resolve ../engine/alerta-wasm/pkg.
COPY --from=wasm /src/engine/alerta-wasm/pkg /app/engine/alerta-wasm/pkg
ARG VITE_API_BASE_URL=https://api-sig.devhooh.com
ARG VITE_MAP_SERVER_URL=https://maps.devhooh.com
ARG VITE_GOOGLE_CLIENT_ID=
ARG VITE_SIG_LANDING_HOSTS=sig.devhooh.com,sig.*
RUN VITE_API_BASE_URL="$VITE_API_BASE_URL" VITE_MAP_SERVER_URL="$VITE_MAP_SERVER_URL" VITE_GOOGLE_CLIENT_ID="$VITE_GOOGLE_CLIENT_ID" VITE_SIG_LANDING_HOSTS="$VITE_SIG_LANDING_HOSTS" npm run build

FROM nginx:1.28-alpine
COPY frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/frontend/dist /usr/share/nginx/html
EXPOSE 80
