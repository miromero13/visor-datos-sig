# Despliegue del frontend en producción

El frontend se compila con Node.js 24 y `npm ci` usando el lockfile existente.
La imagen final sirve archivos locales con nginx; no usa Vite como servidor de
producción ni añade dependencias de CDN. No modifica autenticación ni lógica API.

## Docker Compose

Desde la raíz del repositorio, con Docker y Compose instalados:

```sh
docker compose -f frontend/compose.yaml config --quiet
docker compose -f frontend/compose.yaml build frontend
docker compose -f frontend/compose.yaml up -d frontend
docker compose -f frontend/compose.yaml ps
```

El contexto de compilación es `frontend/` (relativo al Compose).
El servicio `frontend` expone únicamente el puerto interno 80, sin publicar puertos
del host. No incluye backend, bases de datos ni migraciones.
El healthcheck consulta `http://127.0.0.1:80/healthz`.

## URL pública de la API

El argumento de compilación `VITE_API_BASE_URL` vale por defecto
`https://api-visordatossig.devhooh.com`. Para cambiarlo:

```sh
VITE_API_BASE_URL=https://api-visordatossig.devhooh.com docker compose -f frontend/compose.yaml build frontend
docker compose -f frontend/compose.yaml up -d frontend
```

Vite incorpora esta URL pública en el JavaScript durante la compilación.
Cambiar variables del contenedor ya iniciado no cambia el bundle: hay que
reconstruir la imagen. No pasar secretos en argumentos `VITE_*`.
Los archivos `.env*` no se copian al contexto Docker; no son necesarios para
esta imagen.

## Coolify y dominios

En el recurso exclusivo del frontend, seleccionar Docker Compose y el archivo
`/frontend/compose.yaml`, conservando el contexto relativo `frontend/`.
Asignar `https://visordatossig.devhooh.com` al servicio `frontend`, puerto interno
80. El proxy de Coolify termina TLS; nginx sirve HTTP dentro de la red Docker.
El DNS debe apuntar al servidor de Coolify y el certificado HTTPS debe estar válido.

Desplegar el backend por separado con su propio Compose en
`https://api-visordatossig.devhooh.com`. Antes de dar el despliegue por terminado,
confirmar que su CORS admite exactamente `https://visordatossig.devhooh.com`
con credenciales y que las cookies de autenticación funcionan por HTTPS.
El proxy de desarrollo de Vite no existe en producción: nginx no redirige la API.

## Comprobaciones posteriores

```sh
curl --fail https://visordatossig.devhooh.com/healthz
curl --fail --head https://visordatossig.devhooh.com/login
```

El primer comando debe devolver `ok`; una recarga directa de `/login` debe
servir la SPA. Comprobar en el navegador que JavaScript, CSS y fuentes locales
cargan con sus tipos MIME correctos, y que el inicio de sesión usa la API HTTPS
esperada sin errores CORS. Los assets inexistentes devuelven 404, no HTML.
No considerar estas comprobaciones realizadas hasta ejecutarlas en el servidor.

## Validación del código

En una copia de trabajo sin secretos, desde `frontend/`:

```sh
npm ci
VITE_API_BASE_URL=https://api-visordatossig.devhooh.com npm run build
npm test -- --run
```

Estos comandos no reemplazan la comprobación de la imagen, nginx y el healthcheck
en un entorno con Docker.
