# Runbook de despliegue en Coolify

Paso a paso para poner Alerta Cruceña en producción sobre el recurso existente `visor-datos-sig` (PT-36, Etapa 11).
El módulo de agua sigue en el mismo recurso y no cambia (V10). Lo que este documento no sabe se marca **a definir**
o **a verificar**; no se inventan datos (S5, S11).

## 0. Antes de empezar

- [ ] Leer `frontend/docs/deployment.md` y `backend/docs/sqlserver-compose.md` (credenciales automáticas, `init`).
- [ ] El host es Linux x86-64 (SQL Server no corre en ARM). SQL Server Express limita la base a 10 GB.
- [ ] Hay un respaldo reciente y probado si la base ya existe ([respaldos.md](respaldos.md)). **Nunca** borrar un
      volumen ni usar `docker compose down -v`.
- [ ] La CI de `main` está verde, incluido el job «Imágenes Docker» (hoy la CI no corre: GitHub Actions está
      bloqueado por facturación; sin ella, la primera compilación real de las imágenes es la de Coolify).

## 1. DNS y dominios (D22)

Registros DNS apuntando al servidor de Coolify (la IP la conoce el equipo; no se escribe acá):

| Dominio | Servicio de `compose.yaml` | Valor en Coolify |
|---|---|---|
| `alerta.devhooh.com` | `frontend` | `https://alerta.devhooh.com` (mapa público, aviso de privacidad, `/panel`) |
| `sig.devhooh.com` | `frontend` | `https://sig.devhooh.com` (portada de VisorDatosSIG, ya existe) |
| `api-alerta.devhooh.com` | `api` | `https://api-alerta.devhooh.com:8080` (la app Android release usa este) |
| `api-sig.devhooh.com` | `api` | `https://api-sig.devhooh.com:8080` (módulo de agua, ya existe) |

En Coolify, en el campo de dominios de cada servicio, van ambos separados por coma. El sufijo `:8080` solo le
dice a Coolify el puerto interno. `maps.devhooh.com` es otro recurso y no se toca.

**WebSocket.** La Sala de situación y la app usan el hub SignalR `/hubs/operacion` por WebSocket. El Traefik de
Coolify reenvía el `Upgrade` sin etiquetas adicionales; no agregar middlewares que lo bloqueen ni más de una réplica
de `api` (SignalR sin backplane necesita una sola instancia; con dos haría falta afinidad de sesión).

## 2. Variables del recurso

En Coolify, «Environment Variables» del recurso. La lista completa, con su descripción, está en el bloque
«Variables de entorno» del [README de la raíz](../../../README.md#variables-de-entorno). Ninguna es obligatoria
para arrancar: vacía, la API usa su valor por defecto. Para Alerta Cruceña en producción hacen falta:

| Variable | Valor | Origen |
|---|---|---|
| `CORS_ALLOWED_ORIGINS` | `https://sig.devhooh.com,https://alerta.devhooh.com` (es el valor por defecto) | D22; `sig` lo necesita el módulo de agua |
| `GoogleAuth__ClientIds` | IDs de cliente OAuth Android y web, separados por coma | PT-40 (Google Cloud) |
| `VITE_GOOGLE_CLIENT_ID` | El ID de cliente web (mismo que en la lista anterior) | PT-40 |
| `ADMIN_EMAIL` y `ADMIN_PASSWORD` | Correo y contraseña inicial de la primera cuenta administradora (paso 8) | **A definir** por el equipo; la contraseña es secreta |
| `AlertaCrucena__AdministradoresIniciales` | Correos de Google de otras administradoras (opcional) | **A definir** por el equipo |
| `Fcm__ProjectId` y `Fcm__CredentialsFile` | ID del proyecto de Firebase y `/app/fcm/<archivo>.json` | PT-40 (Firebase); ver paso 7 |
| `Analisis__UmbralMinutos` y `Analisis__UmbralJustificacion` | Umbral de accesibilidad y su fuente | **A definir** con fuente; sin ellos el indicador queda nulo |
| `VITE_API_BASE_URL` | `https://api-sig.devhooh.com` (por defecto) o `https://api-alerta.devhooh.com` | Ver nota |

Nota sobre `VITE_API_BASE_URL`: la misma imagen web sirve `sig` y `alerta`, y el bundle lleva una sola URL de API.
Ambos dominios llegan al mismo servicio `api`, así que cualquiera funciona cuando los dos tienen DNS y certificado.
El valor por defecto sigue siendo `api-sig` para no cambiar el módulo de agua; pasar a `api-alerta` es una decisión
del equipo (**a definir**). Las `VITE_*` se incrustan al compilar: cambiarlas exige reconstruir la imagen.

Nunca cargar en Coolify contraseñas de SQL, JWT ni de `sig-admin`: las genera `secret-init` en volúmenes. La única
contraseña que va en Coolify es `ADMIN_PASSWORD` (pedida para la primera cuenta, S12): se cambia en la web al primer
ingreso y después se borra la variable (paso 8).

## 3. Primer despliegue o actualización

1. En el recurso: Docker Compose, directorio base `/`, archivo `/compose.yaml`. Deploy.
2. Orden que impone Compose: `secret-init` → `sqlserver` saludable → `init` → `api`. `frontend` no depende de ellos.
3. **Base nueva** (volumen `sig-sqlserver-data` vacío): `init` crea `VisorDatosSIG` y corre, con el
   `DatabaseScriptRunner` de la API, todos los scripts `ScriptDatabase/01` a `21` (los 11–21 son de Alerta
   Cruceña); crea la cuenta `sig-admin` del módulo de agua con la clave generada, anota los scripts 11–21 en
   `dbo.ScriptsAplicados` y escribe el marcador. Ningún script crea cuentas (ni del módulo de agua ni de Alerta
   Cruceña) ni datos de prueba.
4. **Base existente** (ya inicializada por un despliegue anterior): `init` no vuelve a correr los scripts 01–10 ni
   toca usuarios. Aplica solo los scripts idempotentes (11 en adelante) que falten en `dbo.ScriptsAplicados`, en orden,
   y anota cada uno cuando terminó bien. Una base anterior a Alerta Cruceña recibe así sus tablas en el primer
   redeploy, sin pasos a mano; en los redeploys siguientes no corre nada. Antes del primer redeploy con este cambio,
   hacer un respaldo probado ([respaldos.md](respaldos.md)).

   Si `init` termina con código 1, la API no arranca: mirar el log de `init` (solo dice «Container database
   initialization refused or failed.», sin detalle de SQL), restaurar o diagnosticar a partir del respaldo y volver a
   desplegar; el script que falló quedó sin anotar y se reintenta. No insertar filas en `dbo.ScriptsAplicados` ni el
   marcador a mano. Contra un SQL Server real los scripts 11–21 corrieron solo en CI: **a verificar** en el primer
   despliegue.

   Si la base es de antes de T35 y conserva las cuentas precargadas `admin`, `Juan` o `Pedro` (contraseñas publicadas
   en el repositorio), desactivarlas con el procedimiento de `ScriptDatabase/03_Crear_Usuario.md`. `init` no las borra
   ni las cambia.
5. Comprobar: `curl --fail https://alerta.devhooh.com/healthz` responde `ok` (web),
   `curl --fail https://api-alerta.devhooh.com/healthz` responde `"estado":"ok"` con `listo`, `baseDatos` y `grafo`
   (API; `grafo` es `false` hasta el paso 5), y `curl --fail https://api-alerta.devhooh.com/api/public/tipos-incidente`
   responde 200 (ver [monitoreo.md](monitoreo.md)).

## 4. Nombre del proyecto Compose

Los scripts de `scripts/ops/` necesitan `COMPOSE_PROJECT`, el proyecto Compose que Coolify le asignó al recurso:

```sh
docker ps --format '{{.Names}}  {{.Label "com.docker.compose.project"}}  {{.Label "com.docker.compose.service"}}'
docker volume ls | grep alerta-grafo-data   # debe ser <COMPOSE_PROJECT>_alerta-grafo-data
```

## 5. Red vial: grafo de `alerta-build`

Sin grafo vigente las rutas responden 503 (lo dice la API, no inventa rutas).

1. Fecha del extracto con que se construyó OSRM en `maps.devhooh.com` (P7): leerla del log de `osrm-prepare` o del
   volumen `osrm-data`, sin modificar el servidor de mapas. **A verificar.**
2. En el host, en una carpeta de trabajo (`ALERTA_BUILD_WORKDIR`):

   ```sh
   curl -fLO https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf
   curl -fsSL https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf.md5 | md5sum -c -
   ```

3. Construir, publicar en el volumen y cargar SQL en una sola corrida (el archivo queda en `alerta-grafo-data` antes
   de que la carga lo marque vigente):

   ```sh
   COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
     --input bolivia-latest.osm.pbf --output /grafo/santa-cruz-AAAAMMDD.graph \
     --osrm-snapshot <fecha de P7> --load-db --published-path santa-cruz-AAAAMMDD.graph
   ```

   Código 3: la fecha del `.pbf` no coincide con la de OSRM y no se escribió nada; usar un extracto de la misma
   fecha o decidir `--allow-mismatch` (queda en el manifiesto). La API toma el grafo en la próxima recarga
   (`Ruteo__IntervaloRecargaSegundos`, 60 s por defecto). Detalle: `engine/alerta-build/README.md`.

## 6. Servicios, población y susceptibilidad (Etapa 9)

1. **Servicios de emergencia de OSM** (hospitales y bomberos): la carga del grafo ya llena `dbo.Servicios`. Para
   recargarlos solos con fuente y fecha:

   ```sh
   COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
     servicios --input bolivia-latest.osm.pbf --output servicios.geojson --load-db
   ```

2. **Población por hexágono** (WorldPop, `analysis/`): generar el CSV como dice `analysis/README.md` y cargarlo:

   ```sh
   COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh <ruta>/hexagonos_poblacion.csv analysis/sql/hexagonos.sql
   ```

3. **Susceptibilidad por tramo**: tiene que calcularse con el **mismo** `.pbf` del grafo vigente (el `IdTramo` solo
   vale para su extracto). Las variables las imprime `python -m alerta_analysis carga-sql susceptibilidad`:

   ```sh
   COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh <ruta>/susceptibilidad_tramo.csv \
     analysis/sql/susceptibilidad_tramo.sql SumaPbf=<sha256 del pbf> FechaModelo=<AAAA-MM-DD> 'Fuente=<fuente>'
   ```

La API relee estas tablas cada `Analisis__RecargaDatosSegundos` (300 s por defecto). Detalle:
`backend/docs/analisis.md`.

## 7. Firebase (push)

Cuando exista el proyecto de Firebase (PT-40): descargar el JSON de la cuenta de servicio en el host (nunca al
repositorio ni a un chat) y copiarlo al volumen con dueño 10001 y modo 0400:

```sh
docker run --rm -i --network none -v <proyecto>_alerta-fcm-data:/fcm alpine:3.22 \
  sh -c 'cat > /fcm/cuenta-servicio.json && chown 10001:10001 /fcm/cuenta-servicio.json && chmod 0400 /fcm/cuenta-servicio.json' \
  < <ruta-del-json>
```

Después: `Fcm__CredentialsFile=/app/fcm/cuenta-servicio.json` y `Fcm__ProjectId=<id>` en Coolify, y redeploy.
Sin ellas la API registra «FCM no está configurado» y no envía avisos.

## 8. Primera administradora

1. En Coolify: `ADMIN_EMAIL` (correo de la persona, hasta 50 caracteres) y `ADMIN_PASSWORD` (al menos 16 caracteres
   con mayúscula, minúscula, dígito y símbolo). Redeploy. Al arrancar, la API crea **una** cuenta con ese correo:
   rol `Administrador` en Alerta Cruceña y en el módulo de agua (`backend/docs/cuentas.md`). Si falta una de las dos o
   la contraseña es débil, la API no arranca y su log lo dice en una línea (sin la contraseña).
2. La persona entra en `https://alerta.devhooh.com/panel` con «usuario local» (correo y contraseña) y en el módulo
   de agua (`https://sig.devhooh.com/login`) con los mismos datos. Si después entra con Google con el mismo correo
   verificado, es la misma cuenta.
3. **En seguida**: cambiar la contraseña desde el perfil del módulo de agua («Cambiar contraseña») y borrar
   `ADMIN_PASSWORD` de Coolify. Volver a desplegar con la variable puesta no cambia nada (la cuenta ya existe y nunca
   se sobrescribe), pero no debe quedar guardada.
4. Desde el panel, esa administradora da los roles `Validador` y `Cuadrilla` y vincula cuentas locales del equipo
   (D30). `AlertaCrucena__AdministradoresIniciales` sigue sirviendo para dar `Administrador` a otros correos de Google.
5. La cuenta `sig-admin` del módulo de agua (servicio `init`) sigue existiendo en bases nuevas: su clave está en el
   archivo del servicio `init` (`backend/docs/sqlserver-compose.md`); solo la lee el operador en su consola.
6. Base existente con las cuentas precargadas de antes (`admin`, `Juan`, `Pedro`): desactivarlas con el
   procedimiento de `ScriptDatabase/03_Crear_Usuario.md` (paso 3.4).

## 9. Cierre

- [ ] `maps.devhooh.com` admite `https://alerta.devhooh.com` por CORS (ya configurado el 2026-12-09, según el
      avance; **a verificar** en el navegador).
- [ ] Desde `https://alerta.devhooh.com`: mapa público, ruta, Sala de situación con WebSocket conectado (pestaña
      Red: `/hubs/operacion` con estado 101).
- [ ] Respaldo diario programado y una prueba de restauración registrada ([respaldos.md](respaldos.md)).
- [ ] Monitoreo configurado ([monitoreo.md](monitoreo.md)).
