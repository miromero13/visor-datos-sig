# Línea base de pruebas (PT-01)

Ejecutada el 2026-12-08 sobre `9d611c6` (rama `main`), en macOS con .NET 10.0.402, Node 24.13 y JDK 17.

| Suite | Comando | Resultado |
|---|---|---|
| Backend | `dotnet test backend/VisorDatosSig.Api.Tests` | 132 de 132 pasan. |
| Secretos del contenedor | `sh backend/scripts/test-container-secrets.sh` | Pasa. El propio script aclara que el dueño de los archivos se simula y que el comportamiento en Docker no queda verificado. |
| Web | `cd frontend && npx vitest run` | 67 de 70 pasan; fallan 3 en `src/App.test.tsx`. |
| Web, build | `cd frontend && npm run build` | Compila. Avisa que dos paquetes superan 500 kB (`index` y `maplibre-gl`). |
| Android | `cd mobile && ./gradlew testDebugUnitTest` (JDK 17) | 3 de 3 pasan. |

## Fallas en la web

1. `shows an enabled public login form and navigates back to the project`
2. `keeps every TSX source to one React component declaration`: `MapPage.tsx` declara 8 componentes; la convención admite 1.
3. `keeps the global stylesheet to the Tailwind entry import only`: `src/styles.css` tiene reglas además de `@import "tailwindcss";`.

Las tres existen en `main`; ninguna la introdujo este trabajo.

## Avisos

- `System.Security.Cryptography.Pkcs` 9.0.4 tiene vulnerabilidades conocidas de gravedad alta (GHSA-846f-f764-76mx) y moderada (GHSA-2fmv-rv2c-59x7). Se corrige en la Etapa 1.
- La web no tiene script de lint.
- Docker no está disponible en la máquina local: las pruebas con Testcontainers corren en CI.

## Fecha de la instantánea OSM de OSRM (PT-03, P7)

`maps.devhooh.com` responde (`/health` = `ok`, `/osrm/route` = 200) pero no expone la fecha del extracto. `map-server/scripts/prepare-osrm.sh` descarga `bolivia-latest.osm.pbf` sin guardar la fecha. **Sigue abierto:** hay que leerla en el volumen `osrm-data` del servidor (fecha del `.osm.pbf` o `osmium fileinfo`). Es una lectura, no un cambio en `map-server/`.

## Protocolo de evento de lluvia (PT-04)

Ya está en la sección 9.1 del plan.
