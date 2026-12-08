FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY index.html tsconfig.json vite.config.ts ./
COPY src ./src
ARG VITE_API_BASE_URL=https://api-sig.devhooh.com
ARG VITE_MAP_SERVER_URL=https://maps.devhooh.com
ARG VITE_GOOGLE_CLIENT_ID=
RUN VITE_API_BASE_URL="$VITE_API_BASE_URL" VITE_MAP_SERVER_URL="$VITE_MAP_SERVER_URL" VITE_GOOGLE_CLIENT_ID="$VITE_GOOGLE_CLIENT_ID" npm run build

FROM nginx:1.28-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
