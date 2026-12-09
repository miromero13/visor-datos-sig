# Alerta Cruceña — app Android

App Android de Alerta Cruceña (Etapa 6 de `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`). Proyecto Gradle
propio, separado de `mobile/` (GeoIT Operaciones, que no cambia).

| | |
|---|---|
| Módulo | `:app`, `applicationId` `com.visordatossig.alerta`, nombre «Alerta Cruceña» |
| Plataforma | minSdk 26, targetSdk/compileSdk 35, Java 17, ABI `arm64-v8a`, `armeabi-v7a`, `x86_64` |
| Stack | Kotlin 2.0, Jetpack Compose, Hilt, Navigation Compose, Retrofit/OkHttp, Room, WorkManager, MapLibre Native, CameraX, Play Services Location, Credential Manager + Google ID, Tink |
| Motor | `alerta-core` por UniFFI desde `engine/bindings/android` (build compuesto, ver abajo) |

## Requisitos

- JDK 17 (`JAVA_HOME=$(/usr/libexec/java_home -v 17)` en macOS).
- Android SDK con la plataforma 35 (`ANDROID_HOME` o `sdk.dir` en `alerta-crusena/local.properties`).
- Rust con los targets de Android, el NDK y `cargo-ndk`, para compilar `libalerta_uniffi.so`.

## Compilar

```sh
# 1. Motor: .so por ABI dentro de engine/bindings/android (no se versionan)
cd engine
cargo ndk -t arm64-v8a -t armeabi-v7a -t x86_64 -P 26 \
  -o bindings/android/alerta-core-android/src/main/jniLibs build --release --locked -p alerta-uniffi

# 2. App
cd ../alerta-crusena
./gradlew :app:testDebugUnitTest      # pruebas en la JVM
./gradlew :app:assembleDebug          # app/build/outputs/apk/debug/app-debug.apk
./gradlew :app:assembleRelease        # app-release-unsigned.apk (sin firmar)
./gradlew :app:installDebug           # en un emulador o teléfono conectado
```

Sin las `.so`, `assembleRelease` falla (`checkAlertaCoreNativeLibs`) y `assembleDebug` solo avisa.

### alerta-core (build compuesto)

`settings.gradle.kts` hace `includeBuild("../engine/bindings/android")` y sustituye
`com.visordatossig.alerta:alerta-core-android` por el proyecto `:alerta-core-android` de ese build:
los bindings Kotlin de UniFFI y las `.so` se toman del código fuente del repositorio, sin copiarlos
ni publicar un AAR.

### Pruebas en el dispositivo

`./gradlew :app:connectedDebugAndroidTest` (emulador x86_64/arm64 o teléfono) corre la equivalencia de abajo, la cola
de reportes contra Room en memoria (`PendingReportDaoTest`) y el aviso de seguridad de Riesgo en Compose
(`SafetyNoticeCardTest`).

### Prueba de equivalencia en el dispositivo (V38)

`app/src/androidTest/.../EquivalenceOnDeviceTest` carga los `.graph` y `.json` de
`engine/fixtures/equivalence` como assets de la prueba y ejecuta cada consulta con el mismo código que
la prueba en la JVM (`engine/bindings/android/equivalence-shared`).

```sh
./gradlew :app:connectedDebugAndroidTest   # necesita un emulador x86_64 o un teléfono (adb devices)
```

## Configuración (solo nombres)

Se lee, en este orden, de una propiedad de Gradle (`-P…` o `~/.gradle/gradle.properties`), de
`alerta-crusena/local.properties` (no se versiona) o de una variable de entorno.

| Propiedad | Variable de entorno | Uso |
|---|---|---|
| `alerta.googleWebClientId` | `ALERTA_GOOGLE_WEB_CLIENT_ID` | ID de cliente OAuth **web** del proyecto de Google Cloud: es la audiencia del ID token que pide Credential Manager y tiene que estar en `GoogleAuth__ClientIds` de la API. Si falta, la app compila y muestra «Inicio con Google no configurado». |
| `alerta.apiBaseUrl.debug` | `ALERTA_API_BASE_URL_DEBUG` | API en debug. Por defecto `http://10.0.2.2:5000/` (la API local de `launchSettings.json` vista desde el emulador). |

- Release usa siempre `https://api-alerta.devhooh.com/`.
- Además del cliente web, Google Sign-In en Android necesita un cliente OAuth de tipo Android en el
  mismo proyecto, con `com.visordatossig.alerta` y el SHA-1 del certificado de firma (debug y release).
  Ese ID no se configura en la app. Las cuentas todavía no existen (PT-40).

## Red y seguridad

- Release: solo HTTPS (`src/main/res/xml/network_security_config.xml`). Debug permite HTTP para la
  API local (`src/debug/res/xml/network_security_config.xml`).
- Sesión: `POST /api/auth/google` con el ID token de Google devuelve la sesión Bearer de la API
  (`backend/docs/cuentas.md`). Se guarda cifrada con Tink AES-256-GCM (clave en Android Keystore),
  fuera de las copias de seguridad. `AuthInterceptor` agrega `Authorization: Bearer`, renueva con
  `POST /api/auth/alerta/refresh` antes del vencimiento o después de un `401` (una renovación a la
  vez) y, si la API la rechaza, borra la sesión. «Cerrar sesión» llama a `POST /api/auth/alerta/logout`
  y borra la sesión local aunque no haya red.
- Sin SDK de analítica (D37). El registro HTTP (solo método, URL y código) existe solo en debug.

## Modos por rol

`GET /api/cuentas/yo` decide los modos (el servidor es la autoridad):

| Rol | Modo | Estado |
|---|---|---|
| `Ciudadano` | Mapa con incidentes validados, «¿A dónde vas?» (03 Ruta segura), botón «Reportar» siempre visible (01 Radar de calle) y «Mis reportes» | Listo (PT-23, PT-24) |
| `Validador` | Bandeja de pendientes y validados, detalle con foto, acciones | Listo (PT-25) |
| `Cuadrilla` | 01 Modo misión, con botones grandes de 03 Manos libres | Marcador (PT-27) |
| `Administrador` | Administración | Marcador |

Con más de un rol aparece la barra inferior para cambiar de modo. Sin sesión solo se ve la pantalla
de ingreso: no se puede reportar sin iniciar sesión.

Cuadrilla y Administrador siguen mostrando «Todavía no está disponible en esta versión de la app.» hasta sus
tareas (PT-27 y administración).

## Mapa

MapLibre Native con `https://maps.devhooh.com/styles/bright.json` (las teselas son PMTiles del mismo
servidor). La atribución «© OpenStreetMap contributors · © OpenMapTiles» se muestra siempre sobre el
mapa.

Encima se dibujan, al detenerse la cámara, los incidentes **Validado o Derivado vigentes** de la vista
(`GET /api/public/incidentes?bbox=minLon,minLat,maxLon,maxLat`, color por categoría; al tocarlos se ve el tipo, el
estado o «Derivado a …» y la vigencia) y la ruta segura. Nunca un reporte pendiente (D24, D25).

## Reportar (PT-23)

1. Categoría y tipo de `GET /api/public/tipos-incidente`. Elegir **Riesgo** (o un tipo con
   `muestraAvisoSeguridad`) muestra el aviso de seguridad antes del formulario. Los números de emergencia
   aparecen solo si la API los trae con `numerosVerificados: true` (P13, V28); la app no tiene números propios.
2. Ubicación por GPS (permiso de ubicación al llegar al formulario), ajustable moviendo el mapa bajo el pin. Sin GPS,
   «Elegir en el mapa»: el punto solo cuenta después de un gesto de la persona, nunca el centro inicial.
3. Foto opcional con CameraX (cámara trasera, a la caché de la app, nunca a la galería). Se achica a 1600 px de lado
   mayor y se recomprime a JPEG 80 sin EXIF (la orientación se aplica a los píxeles); la API igual quita los metadatos.
4. Descripción opcional (hasta 500 caracteres).
5. Envío `POST /api/incidentes` `multipart/form-data` (`idTipo`, `lat`, `lon`, `descripcion?`, `foto?`). El código de
   seguimiento (`AC-XXXXX-XXXXX`) se muestra al recibir el 201.

**Cola sin conexión.** Cada reporte se guarda primero en Room (`alerta-crucena.db`, tabla `reportes_pendientes`)
con una clave UUID y después se intenta enviar. Sin red, 429, 401 o error del servidor queda «Pendiente de envío» y
WorkManager (`alerta-envio-reportes`, con red, espera exponencial) lo reintenta. Un 400/403 lo marca «No se envió»
con el mensaje de la API y no se reintenta solo (se puede descartar). Un envío a la vez (mutex): el formulario y
WorkManager nunca mandan la misma fila dos veces, y una fila confirmada (201) nunca se reenvía. La clave viaja en
`Idempotency-Key`, pero **la API todavía no la lee**: si la app muere entre el 201 y la escritura en Room, el
reintento crea un duplicado (queda para la fusión del validador). La foto se borra del teléfono al confirmarse.

**Mis reportes.** La cola local (pendientes y rechazados, con «Reintentar ahora» y «Descartar») más
`GET /api/incidentes/mios` con su estado en voseo (Pendiente, Validado, Derivado a … con su canal oficial,
Resuelto, Venció, No se publicó, Fusionado). Deslizar hacia abajo actualiza.

## Ruta segura (PT-24)

Plan §5.2: destino con Photon (`https://maps.devhooh.com/photon/api`, sesgado a Santa Cruz, 400 ms de espera tras la
última tecla); ruta con OSRM (`/osrm/route/v1/driving/…?overview=full&geometries=polyline6`) desde el teléfono, sin
la sesión; después `POST /api/rutas` con origen (GPS), destino, `osrm` (polilínea) + `osrmPrecision: 6` y
`canal: "App"`.

- `motor: "osrm"`: se dibuja la ruta de OSRM. `motor: "grafo"`: la geometría que devuelve la API.
- `SinRuta`: «No hay ruta segura ahora. Probá más tarde.», sin líneas. `FueraDeRed`: dice si es el origen o el destino.
- Siempre se muestra la fecha de la instantánea OSM del grafo (`fechaInstantaneaOsm`).
- Si OSRM falla (sin red, 429, 502, `NoRoute`, geometría ilegible) se llama a la API sin `osrm` y la tarjeta avisa
  que la calculó Alerta Cruceña con su red vial.
- **Lugares guardados: no están.** La API no tiene `/api/lugares` todavía; la app no los simula.

## Validador (PT-25)

- Bandejas «Pendientes» (`GET /api/incidentes?estado=Pendiente`) y «Validados» (`estado=Validado,Derivado`), con
  pull-to-refresh (sin tiempo real en el teléfono) y el aviso de restricciones sin re-mapear.
- Detalle con la foto (`GET /api/incidentes/{id}/foto`, solo equipo), descripción, tramos sugeridos y sugerencia de
  fusión.
- Validar: tipo corregible y vigencia; por defecto viaja vacío y la API aplica la vigencia del tipo (D31); si se
  cambia, `vigenciaHoras` (más de 0 y hasta 8760); «Hasta resolver» solo en los tipos que lo admiten.
- Rechazar (motivo opcional), fusionar con la sugerencia de la API, derivar, resolver. Los 409 muestran el mensaje
  de la API.
- **Derivar necesita la lista de entidades**, que hoy solo expone `GET /api/admin/entidades` (Administrador): un
  Validador ve el aviso y deriva desde el panel web hasta que la API publique la lista para el equipo.

## Permisos

Ubicación (fina o aproximada) y cámara, pedidos al usarlos. Sin permiso de ubicación, la ruta no se calcula («Activá
la ubicación…») y el punto del reporte se elige en el mapa.
