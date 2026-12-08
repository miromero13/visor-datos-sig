# Despliegue del frontend en producción

El frontend se compila con Node.js 24 y `npm ci` usando el lockfile existente.
La imagen final sirve archivos locales con nginx; no usa Vite como servidor de
producción ni añade dependencias de CDN. No modifica autenticación ni lógica API.

## Docker Compose

La configuración de producción recomendada es `compose.yaml` en la raíz: incluye
`api` y `frontend` en un único recurso de Coolify, `visor-datos-sig`.
Desde la raíz del repositorio, con Docker y Compose instalados y las variables
obligatorias de la API ya configuradas en el entorno:

```sh
docker compose -f compose.yaml config --quiet
docker compose -f compose.yaml build
docker compose -f compose.yaml up -d
docker compose -f compose.yaml ps
```

El frontend usa el contexto `./frontend` y su `Dockerfile`.
El servicio `frontend` expone únicamente el puerto interno 80, sin publicar puertos
del host. Su healthcheck consulta `http://127.0.0.1:80/healthz` y no depende de que
la API esté saludable: la pantalla de inicio de sesión puede cargar mientras
arranca el backend. Autenticarse sí requiere que la API esté disponible.
La configuración original de la API, incluido su puerto interno 8080 y el enlace
local `127.0.0.1:${API_PORT:-5000}:8080`, se conserva. La única adición a su entorno
es `CORS_ALLOWED_ORIGINS`, descrita abajo.
No se añaden bases de datos ni migraciones.

`frontend/compose.yaml` sigue disponible como alternativa para ejecutar solo el
frontend (usar `-f frontend/compose.yaml` y el servicio `frontend`), pero no se
utiliza para crear un tercer recurso de producción.

## URL pública de la API

El argumento de compilación `VITE_API_BASE_URL` vale por defecto
`https://api-sig.devhooh.com`. Para cambiarlo:

```sh
VITE_API_BASE_URL=https://api-sig.devhooh.com docker compose -f compose.yaml build frontend
docker compose -f compose.yaml up -d frontend
```

Vite incorpora esta URL pública en el JavaScript durante la compilación.
Cambiar variables del contenedor ya iniciado no cambia el bundle: hay que
reconstruir la imagen. No pasar secretos en argumentos `VITE_*`.
Los archivos `.env*` no se copian al contexto Docker; no son necesarios para
esta imagen.

## Coolify y dominios

En el recurso existente `visor-datos-sig`, seleccionar Docker Compose con directorio
base `/` y archivo `/compose.yaml`. Asignar ambos dominios en ese mismo recurso:

- Servicio `frontend`: `https://sig.devhooh.com`, puerto interno 80.
- Servicio `api`: `https://api-sig.devhooh.com:8080`, puerto interno 8080.

El sufijo `:8080` indica a Coolify el puerto interno de la API; la URL pública que
usa el frontend sigue siendo `https://api-sig.devhooh.com`.
El proxy de Coolify termina TLS; nginx sirve HTTP dentro de la red Docker.
El DNS debe apuntar al servidor de Coolify y el certificado HTTPS debe estar válido.
Mantener las variables obligatorias y la configuración de seguridad existentes de
la API en Coolify; no ejecutar migraciones como parte de este despliegue.

| Variable pública de la API | Valor por defecto | Uso |
|---|---|---|
| `CORS_ALLOWED_ORIGINS` | `https://sig.devhooh.com` | Orígenes permitidos, separados por comas. |

El servicio `api` de `compose.yaml` pasa explícitamente esta variable al contenedor
con `${CORS_ALLOWED_ORIGINS:-https://sig.devhooh.com}`. Configurarla en Coolify
permite sobrescribir el valor por defecto; no basta con definirla allí sin incluirla
en el entorno del servicio Compose. No es un secreto ni un argumento de compilación.

`map-server` permanece como recurso separado, únicamente para mapas.
No usar ni modificar el recurso Alerta Cruceña.
Antes de dar el despliegue por terminado, confirmar que el CORS de la API admite
exactamente `https://sig.devhooh.com` con credenciales y que las cookies
de autenticación funcionan por HTTPS.
El proxy de desarrollo de Vite no existe en producción: nginx no redirige la API.

## Comprobaciones posteriores

```sh
curl --fail https://sig.devhooh.com/healthz
curl --fail --head https://sig.devhooh.com/login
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
VITE_API_BASE_URL=https://api-sig.devhooh.com npm run build
npm test -- --run
```

Estos comandos no reemplazan la comprobación de la imagen, nginx y el healthcheck
en un entorno con Docker.
