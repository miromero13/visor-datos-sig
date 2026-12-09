# Despliegue del frontend en producción

El frontend se compila con Node.js 24 y `npm ci` usando el lockfile existente.
La imagen final sirve archivos locales con nginx; no usa Vite como servidor de
producción ni añade dependencias de CDN. No modifica autenticación ni lógica API.

## Docker Compose

La configuración de producción recomendada es `compose.yaml` en la raíz: incluye
`secret-init`, `sqlserver` (SQL Server 2022 Express), `init`, `api` y `frontend` en un único
recurso de Coolify, `visor-datos-sig`. SQL requiere Linux x86-64 y Express tiene
un límite de 10 GB de datos por base. Ver [operación SQL](../../backend/docs/sqlserver-compose.md).
Desde la raíz del repositorio, con Docker y Compose instalados:

```sh
docker compose -f compose.yaml config --quiet
docker compose -f compose.yaml build
docker compose -f compose.yaml up -d
docker compose -f compose.yaml ps
```

El frontend usa como contexto la **raíz del repositorio** y `frontend/Dockerfile`
(`context: .`, `dockerfile: frontend/Dockerfile`), porque la imagen compila también
el paquete WebAssembly de la Mesa de escenarios desde `engine/alerta-wasm`: una
etapa `wasm` (`rust:1.100.1-bookworm`, la misma versión fijada en la etapa nativa de
`backend/Dockerfile`, + wasm-pack 0.15.1, `wasm-pack build --release --target web`) que la etapa de Node copia antes de `npm run build`. El contexto se
filtra con `frontend/Dockerfile.dockerignore` (BuildKit), no con el `.dockerignore`
de la raíz: solo entran `frontend/` y `engine/`, sin `node_modules`, `target/`,
`pkg*/` ni archivos `.env`. El paquete nunca se versiona; sin él `npm run build`
falla (ver `frontend/docs/alerta-crucena.md`, «Paquete WebAssembly»).
El servicio `frontend` expone únicamente el puerto interno 80, sin publicar puertos
del host. Su healthcheck consulta `http://127.0.0.1:80/healthz` y no depende de que
la API esté saludable: la pantalla de inicio de sesión puede cargar mientras
arranca el backend. Autenticarse sí requiere que la API esté disponible.
La API conserva el puerto interno 8080 y el enlace local
`127.0.0.1:${API_PORT:-5000}:8080`. Espera SQL saludable e inicialización exitosa;
el frontend no depende de esos servicios. SQL solo expone 1433 en la red interna,
sin publicarlo en el host. Los volúmenes conservan la base nueva y las evidencias
en `/app/uploads/evidencias`, las fotos de Alerta Cruceña en `/app/uploads/incidentes`
(`alerta-fotos-data`), el grafo en `/app/grafo` (`alerta-grafo-data`) y el archivo de
Firebase en `/app/fcm` (`alerta-fcm-data`); no se usa ni importa la base anterior.
Respaldos, monitoreo y runbook de despliegue: `docs/fair/operacion/`.
La compilación no requiere secretos. `secret-init` los genera automáticamente al
primer arranque del servidor, en volúmenes privados persistentes; ante claves
parciales, permisos incorrectos o archivos ausentes, el arranque falla cerrado.

`frontend/compose.yaml` sigue disponible como alternativa para ejecutar solo el
frontend (usar `-f frontend/compose.yaml` y el servicio `frontend`; su contexto también
es la raíz, `..`), pero no se utiliza para crear un tercer recurso de producción.

## Ruteo por dominio

La misma imagen responde en `sig.devhooh.com` y `alerta.devhooh.com`. En un host de
portada, `/` muestra la portada de VisorDatosSIG; en cualquier otro, el mapa público de
Alerta Cruceña.

| Variable | Valor por defecto | Uso |
|---|---|---|
| `VITE_SIG_LANDING_HOSTS` | `sig.devhooh.com,sig.*` | Hosts de portada, separados por comas (`sig.*` = cualquier host que empiece con `sig.`). Se incorpora al bundle al compilar (`ARG` del `Dockerfile`). |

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

## Servidor de mapas

Los mapas (`Visor de mapa`, asignaciones y monitoreo) usan MapLibre GL JS con
los estilos del servidor de mapas propio; no se pide nada a
`tile.openstreetmap.org`, OpenTopoMap, Esri ni AWS.

| Variable | Valor por defecto | Uso |
|---|---|---|
| `VITE_MAP_SERVER_URL` | `https://maps.devhooh.com` | Base de `/styles/bright.json` (operación), `/styles/dark.json` (Modo feria) y de la búsqueda Photon (`/photon/api`, `/photon/reverse`). |

- Los estilos referencian el mapa base como `pmtiles://…/tiles/bolivia.pmtiles`;
  la web registra el protocolo `pmtiles` antes de crear cada mapa.
- La búsqueda de direcciones espera 400 ms después de la última tecla y
  necesita al menos 3 caracteres, para respetar el límite de 20 solicitudes/s
  por IP de Photon. Los resultados se sesgan hacia Santa Cruz de la Sierra.
- La atribución "© OpenStreetMap contributors" y "© OpenMapTiles" queda visible
  en cada mapa y se agrega al pie de las capturas PNG e impresiones.
- El mapa base llega hasta zoom 14; por encima se amplía sin detalle nuevo.
  No hay imagen satelital ni relieve: la vista 3D es una perspectiva inclinada.
- Como `VITE_API_BASE_URL`, se incorpora al bundle durante la compilación: el
  `Dockerfile` la recibe como argumento (`ARG VITE_MAP_SERVER_URL`) y `compose.yaml`
  la pasa con `${VITE_MAP_SERVER_URL:-https://maps.devhooh.com}`.
- El servidor de mapas debe admitir por CORS el origen de esta web
  (`https://sig.devhooh.com`). Es configuración de entorno del servidor de mapas
  (`CORS_ORIGINS` en Coolify), no código; revisarla antes de dar el despliegue
  por terminado.

## Inicio de sesión con Google (Alerta Cruceña)

`/panel` (panel del equipo) y el componente `GoogleSessionGate` (rutas del mapa
público, D40) ofrecen "Ingresá con Google" con Google Identity Services.

| Variable | Valor por defecto | Uso |
|---|---|---|
| `VITE_GOOGLE_CLIENT_ID` | sin valor | ID de cliente OAuth **web** del proyecto de Google Cloud. Debe estar también en `GoogleAuth__ClientIds` de la API. |

- Sin la variable no se carga ningún script de Google y `/panel` muestra solo el
  ingreso con cuenta local. `compose.yaml` la pasa como argumento de compilación
  (`${VITE_GOOGLE_CLIENT_ID:-}`): definirla en Coolify y reconstruir la imagen.
- Con la variable, el script `https://accounts.google.com/gsi/client` se carga
  solo cuando se muestra el botón. El ID de cliente no es secreto, pero como las
  demás `VITE_*` se incorpora al bundle al compilar: el `Dockerfile` la recibe
  como argumento de compilación (`ARG VITE_GOOGLE_CLIENT_ID`).
- En Google Cloud, el cliente web debe tener como orígenes JavaScript
  autorizados los dominios de la web (por ejemplo `https://alerta.devhooh.com`).
- nginx no envía `Content-Security-Policy`; si se agrega una, debe permitir
  `https://accounts.google.com` en `script-src`, `frame-src` y `connect-src`.
- `/login` (módulo de agua) no cambió. En `/panel`, no tener sesión del agua no
  redirige a `/login`.
- La raíz `/` es el mapa público de Alerta Cruceña, salvo en un host de portada
  (ver «Ruteo por dominio»); la portada de VisorDatosSIG está siempre en `/sig`; `/feria`, `/privacidad`, `/condiciones` y `/panel` también son de
  Alerta Cruceña. Ver `frontend/docs/alerta-crucena.md`.
- La Sala de situación abre el hub SignalR `{VITE_API_BASE_URL}/hubs/operacion` con
  la cookie de sesión: el CORS de la API debe admitir el origen de la web con
  credenciales y el proxy debe dejar pasar WebSocket. Las rutas piden OSRM a
  `{VITE_MAP_SERVER_URL}/osrm/route/v1/driving/…` desde el navegador, así que el CORS
  del servidor de mapas también debe admitir `https://alerta.devhooh.com`.
- `/panel` también ofrece "Ingresá con tu cuenta local del equipo"
  (`POST /api/auth/alerta/local`, D30). Una persona sin Google entra así cuando
  una administradora vinculó su usuario local; sin vínculo la API responde el
  mensaje «Tu cuenta local todavía no está vinculada…» y, tras demasiados
  intentos fallidos, `429` («Demasiados intentos fallidos…»). Ver
  `backend/docs/cuentas.md`.

## Coolify y dominios

En el recurso existente `visor-datos-sig`, seleccionar Docker Compose con directorio
base `/` y archivo `/compose.yaml`. Asignar los dominios (D22) en ese mismo recurso,
separados por coma en cada servicio:

- Servicio `frontend`: `https://alerta.devhooh.com,https://sig.devhooh.com`, puerto interno 80.
- Servicio `api`: `https://api-alerta.devhooh.com:8080,https://api-sig.devhooh.com:8080`,
  puerto interno 8080. La app Android release usa `api-alerta`; la web, la URL de
  `VITE_API_BASE_URL`.

El Traefik de Coolify reenvía el WebSocket del hub `/hubs/operacion` sin etiquetas
extra; `api` corre en una sola réplica. Paso a paso completo:
`docs/fair/operacion/despliegue.md`.

El sufijo `:8080` indica a Coolify el puerto interno de la API; la URL pública que
usa el frontend sigue siendo `https://api-sig.devhooh.com`.
El proxy de Coolify termina TLS; nginx sirve HTTP dentro de la red Docker.
El DNS debe apuntar al servidor de Coolify y el certificado HTTPS debe estar válido.
No configurar manualmente contraseñas ni claves antiguas pegadas en chats. No usar
secretos como build args ni variables `VITE_*`. El preparador Alpine 3.22 genera
nuevas claves CSPRNG, sin imprimirlas, en tres volúmenes privados independientes:
`sig-sql-password`, `sig-jwt-key` y `sig-admin-password`. SQL monta solo SQL; API
monta SQL/JWT; init monta SQL/administrador. Todos los consumidores montan las
credenciales en solo lectura. El Compose pasa únicamente rutas `*_FILE`, nunca
valores secretos de Coolify. El frontend no recibe ninguna clave.

`SIG_BOOTSTRAP_ADMIN_USERNAME` es opcional y público, por defecto `sig-admin`;
no usar `admin` ni nombres de cuentas semilla. El operador puede leer su propia
contraseña inicial directamente en su consola Coolify del servicio init, archivo
`/run/secrets/admin/password`; no compartirla con el asistente ni copiarla a logs.
El asistente nunca obtiene los valores.

Los tres archivos y su marcador final se conservan en redeploys; no hay rotación
automática ni regeneración contra datos SQL existentes. Respaldar y conservar las
tres credenciales junto con la base y las evidencias, incluidos permisos y dueños.
Un conjunto parcial o inválido requiere recuperación manual sin borrar datos.
No se configura una conexión externa: `--container-api` y `--container-bootstrap`
construyen la conexión interna fija y reemplazan ambos nombres de connection string.

Init crea únicamente una base nueva, ejecuta los scripts con timeout 600 segundos,
desactiva las cuentas semilla inseguras y crea el administrador con el mecanismo
de contraseñas existente. Solo entonces escribe el marcador de éxito y permite
arrancar API. Una base marcada válida se conserva sin repetir scripts ni cambiar
cuentas; modificar la contraseña inicial en Coolify no resetea usuarios existentes.
Una base sin marcador, parcial u otra base de usuario bloquea el arranque: requiere
diagnóstico manual y **backup primero; nunca borrar el volumen**. No ejecutar
migraciones manuales para eludir esa protección. Consultar ayuda con
`--container-api --help` o `--container-bootstrap --help`; el CLI previo
`--migrate-database` permanece independiente y sin cambios.
Ver detalles y validación SQL/Docker pendiente en la guía enlazada.

| Variable pública de la API | Valor por defecto | Uso |
|---|---|---|
| `CORS_ALLOWED_ORIGINS` | `https://sig.devhooh.com,https://alerta.devhooh.com` | Orígenes permitidos, separados por comas. |

El servicio `api` de `compose.yaml` pasa explícitamente esta variable al contenedor
con `${CORS_ALLOWED_ORIGINS:-https://sig.devhooh.com,https://alerta.devhooh.com}`, igual
que el resto de las variables de la API (lista completa en el bloque «Variables de
entorno» del `README.md` de la raíz). Configurarla en Coolify
permite sobrescribir el valor por defecto; no basta con definirla allí sin incluirla
en el entorno del servicio Compose. No es un secreto ni un argumento de compilación.

`map-server` permanece como recurso separado, únicamente para mapas.
No usar ni modificar el recurso Alerta Cruceña.
Antes de dar el despliegue por terminado, confirmar que el CORS de la API admite
exactamente `https://sig.devhooh.com` y `https://alerta.devhooh.com` con credenciales y que las cookies
de autenticación funcionan por HTTPS.
El proxy de desarrollo de Vite no existe en producción: nginx no redirige la API.

## Comprobaciones posteriores

```sh
curl --fail https://sig.devhooh.com/healthz
curl --fail --head https://sig.devhooh.com/login
curl --fail https://alerta.devhooh.com/healthz
curl --fail --head https://alerta.devhooh.com/panel
```

Los comandos de `/healthz` deben devolver `ok`; una recarga directa de `/login` debe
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
