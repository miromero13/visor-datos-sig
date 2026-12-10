# Alerta Cruceña — app Android

App Android de Alerta Cruceña (Etapa 6 de `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`). Proyecto Gradle
propio, separado de `mobile/` (GeoIT Operaciones, que no cambia).

| | |
|---|---|
| Módulo | `:app`, `applicationId` `com.visordatossig.alerta`, nombre «Alerta Cruceña» |
| Plataforma | minSdk 26, targetSdk/compileSdk 35, Java 17, ABI `arm64-v8a`, `armeabi-v7a`, `x86_64` |
| Stack | Kotlin 2.0, Jetpack Compose, Hilt, Navigation Compose, Retrofit/OkHttp, Room, WorkManager, MapLibre Native, CameraX, Play Services Location, Credential Manager + Google ID, Tink |
| Motor | `alerta-core` por UniFFI desde `engine/bindings/android` (build compuesto, ver abajo) |

### Modo Ciudadano: «Radar de calle» (S22)

Sigue `design/alerta-crucena-movil-ciudadana/01-radar-de-calle.html` en los dos temas (claro «Turno», oscuro «Radar»),
solo con datos reales:

- **Radar**: mapa a pantalla completa, marca y «Buscar calle o destino» flotantes, panel deslizable con los incidentes
  validados de la vista (`GET /api/public/incidentes?bbox=`, ordenados por distancia al centro del mapa), avisos «Sin
  conexión» y de error, y el aviso de lluvia solo con una alerta vigente de `GET /api/public/clima/alerta` (nivel,
  mensaje y milímetros tal como los da la API; no hay serie por hora, así que no hay barras).
- **Reportar**: un toque abre el reporte; mantenerlo 650 ms abre el selector con los tipos del catálogo
  (`GET /api/public/tipos-incidente`). El reporte tiene fichas de tipo, «GPS + cámara» / «Tocar el mapa», foto
  opcional, descripción de hasta 280 caracteres, «Pendiente de envío» (cola sin conexión) y error con reintento.
- **Mis reportes**: código de seguimiento, píldora y riel con los estados de `GET /api/incidentes/mios`. No hay consulta
  por código de otra persona porque la API no la tiene.
- **Ruta**: tiempo y distancia de `POST /api/rutas` (o de la copia sin conexión) y «Sin ruta» sin líneas rectas. Nunca una
  ruta que pase por un bloqueo vigente (S32, ver «Ruta segura»). La API
  no devuelve los tramos evitados ni una «ruta habitual» para comparar, así que la app no los muestra.
- El botón de tema está en la barra de cada pantalla, en el ingreso y en la carga.
- **Lugares guardados en el mapa** (S26): los de `GET /api/lugares` se dibujan con una estrella y su nombre corto; tocar
  uno lo pone como destino.

### Navegación en auto (S26)

«Iniciar viaje» en la tarjeta de la ruta abre la pantalla de viaje (paquete `nav`, lógica pura con pruebas en la JVM;
pantalla en `ui/nav`, estado en `ui/modes/NavegacionViewModel`):

- **Maniobras**: OSRM de maps.devhooh.com con `steps=true` (tipos y modificadores a textos en voseo, por ejemplo «En
  200 m, girá a la derecha por Av. Cañoto»). Si la API devuelve otra geometría (desvío por un corte validado), las
  maniobras salen de OSRM con hasta 20 puntos de paso sobre esa geometría (`waypoints=0;N`); si no encajan (a más de
  35 m) o OSRM no responde, salen de los giros de más de 35° de la línea, sin nombres de calles. Respuestas reales
  guardadas en `app/src/test/resources/osrm/`.
- **Cámara**: «Centrado en navegación» (rumbo arriba, inclinada 45°, zoom según la velocidad) o «Fijo al norte»; al
  mover el mapa con el dedo aparece «Recentrar». Con «Reducir movimiento» la cámara salta sin animación.
- **Pantalla**: cartel con ícono, distancia y calle de la próxima maniobra, «Después: …», hora de llegada, tiempo y
  distancia que faltan, calle actual y «Terminar viaje»; botones de 64 dp, sin formularios. Pantalla siempre encendida.
- **Voz**: TextToSpeech del teléfono en español (es-BO o es) con foco de audio transitorio (baja la música); botón de
  silencio. Avisa a 300 m (800 m a más de 60 km/h), a 100 m y en la maniobra.
- **En vivo**: cada 45 s (y al volver a la app o recuperar la red) pide los incidentes validados alrededor de la ruta
  que falta (`GET /api/public/incidentes?bbox=`) y muestra los que están a 50 m o menos («Incidente confirmado en tu
  ruta: …»); vuelve a pedir `POST /api/rutas` desde la posición y cambia sola si la ruta nueva evita ese incidente o
  desvía por el grafo (corte nuevo): «Recalculando: hay un corte confirmado en tu ruta». S32: también revisa lo que falta
  de la ruta contra los bloqueos de la copia sin conexión; si pasa por uno, pide al grafo y toma el desvío aunque sea
  corto (menos de 100 m distintos). Solo adopta rutas revisadas: nunca la línea cruda de OSRM. Si no hay ruta segura,
  sigue la actual y muestra «No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.»
- **Fuera de ruta**: a más de 40 m durante 8 s, o a contramano en movimiento, pide otra ruta desde la posición (con la
  misma garantía de S32: sin ruta segura no cambia y lo dice).
- **Límites**: un pedido de ruta cada 30 s (cada 10 s fuera de ruta); un 429 espera 30 s, 60 s, … hasta 5 min. Sin
  conexión sigue con la última ruta y muestra «Sin conexión: sin datos en vivo».
- **Llegada**: a menos de 30 m, «Llegaste a destino».
- **Ubicación**: el mismo proveedor de la app (FusedLocationProvider, alta precisión), cada 1 s y solo con la app a la
  vista (no hay servicio en segundo plano). Usa los permisos de ubicación que ya estaban en el manifiesto; el manifiesto
  suma solo la consulta `android.intent.action.TTS_SERVICE` (visibilidad del motor de voz, no es un permiso).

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

# 1b. Motor para el host: las pruebas V39 en la JVM lo cargan con JNA (sin él se saltan con un aviso)
cargo build --release --locked -p alerta-uniffi

# 2. App
cd ../alerta-crusena
./gradlew :app:testDebugUnitTest      # pruebas en la JVM
./gradlew :app:assembleDebug          # app/build/outputs/apk/debug/app-debug.apk
./gradlew :app:bundleRelease          # app/build/outputs/bundle/release/app-release.aab (R8; firmado solo con la firma configurada)
./gradlew :app:assembleRelease        # app-release-unsigned.apk, o app-release.apk con la firma configurada
./gradlew :app:installDebug           # en un emulador o teléfono conectado
```

Sin las `.so`, `assembleRelease`/`bundleRelease` fallan (`checkAlertaCoreNativeLibs`) y `assembleDebug` solo avisa.

### Release: R8, AAB y firma (T32)

- **R8 y recursos:** `release` tiene `isMinifyEnabled` e `isShrinkResources` (R8 en modo completo). Las reglas propias
  están en `app/proguard-rules.pro` (atributos para Retrofit, búsqueda de serializadores de kotlinx.serialization,
  Credential Manager, avisos de anotaciones que faltan); las de UniFFI/JNA vienen de
  `engine/bindings/android/alerta-core-android/consumer-rules.pro` y las de Retrofit, OkHttp, Room, Hilt, WorkManager,
  MapLibre y Tink, de cada biblioteca. El `mapping.txt` queda en `app/build/outputs/mapping/release/` y se sube a Play con
  cada AAB (no se versiona).
- **Firma:** con las cuatro `ALERTA_RELEASE_*` (o `alerta.release.*`, ver «Variables de entorno») el release se firma con
  esa clave (la clave de subida de Play App Signing). Sin ninguna, el AAB y el APK salen sin firmar; con algunas y no todas,
  la compilación falla diciendo cuáles faltan. El keystore nunca va al repositorio (`*.jks` y `*.keystore` en `.gitignore`).
- **Versión:** `ALERTA_VERSION_CODE` (entero de 1 a 2100000000; por defecto 1) y `ALERTA_VERSION_NAME` (por defecto 0.1.0).
- Tamaños medidos el 2026-12-09 (sin `google-services.json`): APK release sin firmar 55,0 MB → 42,3 MB y AAB 29,6 MB →
  21,0 MB al activar R8. La mayor parte son las `.so` de MapLibre y de alerta-core por ABI.
- Publicación en Google Play (ficha, seguridad de los datos, permisos, eliminación de cuenta, lanzamiento por etapas):
  [`docs/play-store.md`](docs/play-store.md).

### Compilación minificada (pruebas del dispositivo sobre R8)

El tipo de compilación `minified` es igual a `release` (R8, recursos, `https://api-alerta.devhooh.com/`, solo HTTPS) pero
firmado con la clave de debug, para instalarlo en un emulador. Nunca se publica. Las pruebas del dispositivo corren sobre él
con la propiedad `alerta.testBuildType`:

```sh
./gradlew -Palerta.testBuildType=minified :app:connectedMinifiedAndroidTest
```

`app/proguard-minified-tests.pro` (solo para `minified`) conserva lo que las pruebas llaman directo (paquetes `offline`,
`route`, `report`, `cuadrilla`, `session`, `map`) y las bibliotecas que comparten la app y el APK de prueba (Kotlin,
corrutinas, Compose, AndroidX base, Room, OkHttp, Retrofit: el APK de prueba usa las de la app). JNA/UniFFI, Tink, MapLibre,
Hilt, WorkManager, Credential Manager y los DTO de la API quedan minificados como en release. `ReleaseBuildSmokeTest` abre
la app (grafo de Hilt), cifra y lee la sesión con Tink, lee un `Envelope<CuentaData>` con Retrofit y espera los callbacks
nativos de MapLibre con el estilo de `maps.devhooh.com` (necesita red en el emulador).

### alerta-core (build compuesto)

`settings.gradle.kts` hace `includeBuild("../engine/bindings/android")` y sustituye
`com.visordatossig.alerta:alerta-core-android` por el proyecto `:alerta-core-android` de ese build:
los bindings Kotlin de UniFFI y las `.so` se toman del código fuente del repositorio, sin copiarlos
ni publicar un AAR.

### Pruebas en el dispositivo

`./gradlew :app:connectedDebugAndroidTest` (emulador x86_64/arm64 o teléfono) corre la equivalencia de abajo, la ruta sin
conexión V39 (`OfflineRouteOnDeviceTest`, ver «Ruteo sin conexión»), las colas de reportes y ejecuciones contra Room en memoria
(`PendingReportDaoTest`, `PendingExecutionDaoTest`), el aviso de seguridad de Riesgo en Compose (`SafetyNoticeCardTest`) y el humo
del release (`ReleaseBuildSmokeTest`). Con `-Palerta.testBuildType=minified` y `:app:connectedMinifiedAndroidTest` corren
las mismas sobre el código con R8 (ver «Compilación minificada»). Con más de un dispositivo conectado, `ANDROID_SERIAL`
elige uno.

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
| `alerta.versionCode` | `ALERTA_VERSION_CODE` | `versionCode` (entero creciente por subida a Play). Por defecto `1`. |
| `alerta.versionName` | `ALERTA_VERSION_NAME` | `versionName`. Por defecto `0.1.0`. |
| `alerta.release.storeFile` | `ALERTA_RELEASE_STORE_FILE` | Ruta al keystore de la clave de subida (fuera del repositorio). |
| `alerta.release.storePassword` | `ALERTA_RELEASE_STORE_PASSWORD` | Contraseña del keystore (secreto). |
| `alerta.release.keyAlias` | `ALERTA_RELEASE_KEY_ALIAS` | Alias de la clave. |
| `alerta.release.keyPassword` | `ALERTA_RELEASE_KEY_PASSWORD` | Contraseña de la clave (secreto). |
| `alerta.testBuildType` | `ALERTA_TEST_BUILD_TYPE` | Tipo de compilación de las pruebas del dispositivo: `debug` (por defecto) o `minified`. |

Avisos push: el archivo `app/google-services.json` del proyecto de Firebase (no se versiona, ver «Avisos push»).

- Release usa siempre `https://api-alerta.devhooh.com/`.
- Además del cliente web, Google Sign-In en Android necesita un cliente OAuth de tipo Android en el
  mismo proyecto, con `com.visordatossig.alerta` y el SHA-1 del certificado de firma (debug y release).
  Ese ID no se configura en la app. Las cuentas todavía no existen (PT-40).

## Variables de entorno

Todo lo que lee la compilación (`app/build.gradle.kts`, `settings.gradle.kts`) y las herramientas de «Compilar». Las
`ALERTA_*` también se pueden dar como propiedad de Gradle o en `local.properties` (tabla de arriba), que tienen
prioridad sobre la variable. La app no lee variables en el teléfono: quedan fijas en `BuildConfig`.

```bash
# --- Configuración de la app (BuildConfig) ---
# ID de cliente OAuth web de Google Cloud (BuildConfig.GOOGLE_WEB_CLIENT_ID; propiedad alerta.googleWebClientId).
# Opcional; sin valor por defecto (sin él: «Inicio con Google no configurado»). No es secreto (identificador público).
export ALERTA_GOOGLE_WEB_CLIENT_ID=<id-cliente-web>
# API de la compilación debug (BuildConfig.API_BASE_URL; propiedad alerta.apiBaseUrl.debug). Opcional; por defecto
# http://10.0.2.2:5000/. Release usa siempre https://api-alerta.devhooh.com/. No es secreto.
export ALERTA_API_BASE_URL_DEBUG=http://10.0.2.2:5000/
# BuildConfig.PUSH_FCM no es una variable: vale true solo si existe app/google-services.json (no se versiona).

# --- Versión y firma del release (Play) ---
# versionCode del AAB/APK (propiedad alerta.versionCode); entero de 1 a 2100000000, mayor en cada subida a Play.
# Opcional; por defecto 1. No es secreto.
export ALERTA_VERSION_CODE=1
# versionName (propiedad alerta.versionName). Opcional; por defecto 0.1.0. No es secreto.
export ALERTA_VERSION_NAME=0.1.0
# Keystore de la clave de subida de Play App Signing (propiedad alerta.release.storeFile), fuera del repositorio.
# Opcional; sin valor por defecto. Sin las cuatro ALERTA_RELEASE_* el release sale sin firmar; con algunas y no todas,
# la compilación falla. No es secreto (la ruta), pero el archivo sí lo es.
export ALERTA_RELEASE_STORE_FILE=<ruta-al-keystore>
# Contraseña del keystore (propiedad alerta.release.storePassword). Opcional; sin valor por defecto. Secreto.
export ALERTA_RELEASE_STORE_PASSWORD=<secreto>
# Alias de la clave de subida (propiedad alerta.release.keyAlias). Opcional; sin valor por defecto. No es secreto.
export ALERTA_RELEASE_KEY_ALIAS=<alias>
# Contraseña de la clave (propiedad alerta.release.keyPassword). Opcional; sin valor por defecto. Secreto.
export ALERTA_RELEASE_KEY_PASSWORD=<secreto>

# --- Pruebas en el dispositivo ---
# Tipo de compilación que prueban connected*AndroidTest (propiedad alerta.testBuildType): debug o minified (R8, ver
# «Compilación minificada»). Opcional; por defecto debug. No es secreto.
export ALERTA_TEST_BUILD_TYPE=debug

# --- Pruebas en la JVM (V39) ---
# Carpeta con libalerta_uniffi del host que carga JNA en :app:testDebugUnitTest (propiedad de Gradle alertaNativeDir;
# también -PalertaNativeDir=…). Opcional; por defecto engine/target/release. Sin la biblioteca, las pruebas V39 en la JVM
# se saltan. No es secreto.
export ORG_GRADLE_PROJECT_alertaNativeDir=<ruta-a-engine/target/release>

# --- Herramientas ---
# JDK 17 para Gradle. Obligatoria si el java por defecto no es 17; sin valor por defecto. No es secreto.
export JAVA_HOME="$(/usr/libexec/java_home -v 17)"
# Android SDK con la plataforma 35. Obligatoria si no está sdk.dir en local.properties; sin valor por defecto.
# No es secreto.
export ANDROID_HOME=<ruta-al-android-sdk>
# NDK que usa cargo ndk para compilar libalerta_uniffi.so. Obligatoria para el paso 1 de «Compilar» si cargo-ndk
# no lo encuentra solo; sin valor por defecto. No es secreto.
export ANDROID_NDK_HOME=<ruta-al-ndk>
# Dispositivo de adb (por ejemplo emulator-5554) en el que corren connected*AndroidTest cuando hay más de uno conectado.
# Opcional; sin valor por defecto (con uno solo no hace falta). No es secreto.
export ANDROID_SERIAL=<serie-de-adb>
```

## Red y seguridad

- Release: solo HTTPS (`src/main/res/xml/network_security_config.xml`). Debug permite HTTP para la
  API local (`src/debug/res/xml/network_security_config.xml`).
- Sesión: `POST /api/auth/google` con el ID token de Google devuelve la sesión Bearer de la API
  (`backend/docs/cuentas.md`). Se guarda cifrada con Tink AES-256-GCM (clave en Android Keystore),
  fuera de las copias de seguridad. `AuthInterceptor` agrega `Authorization: Bearer`, renueva con
  `POST /api/auth/alerta/refresh` antes del vencimiento o después de un `401` (una renovación a la
  vez) y, si la API la rechaza, borra la sesión. «Cerrar sesión» llama a `POST /api/auth/alerta/logout`
  y borra la sesión local aunque no haya red. Antes da de baja el teléfono para avisos (ver «Avisos push»).
- Sin SDK de analítica (D37). El registro HTTP (solo método, URL y código) existe solo en debug. Ver «Sin analítica».

## Modos por rol

`GET /api/cuentas/yo` decide los modos (el servidor es la autoridad):

| Rol | Modo | Estado |
|---|---|---|
| `Ciudadano` | Mapa con incidentes validados, «¿A dónde vas?» (03 Ruta segura), botón «Reportar» siempre visible (01 Radar de calle), «Mis reportes» y «Mis lugares» | Listo (PT-23, PT-24) |
| `Validador` | Bandeja de pendientes y validados, detalle con foto, acciones | Listo (PT-25) |
| `Cuadrilla` | Dos modos con un mismo diseño claro/oscuro: «Turno en una pantalla» (02: mapa de órdenes, hoja «Órdenes de hoy», «Mantener para cerrar») y «Manos libres» (03: una orden por pantalla, botones enormes); órdenes propias, ruta segura con respaldo offline, ejecución con foto/GPS y cola offline idempotente | Listo (PT-27, PT-62, T45c) |
| `Administrador` | Administración: explica que roles, entidades y auditoría se administran en el panel web y abre `https://alerta.devhooh.com/panel` | Listo (la administración completa es del panel) |

**Modo de inicio (S27):** sin elección a mano la app abre en Cuadrilla, Validador, Administrador o Ciudadano, en ese orden de prioridad según los roles de `GET /api/cuentas/yo` (se vuelve a leer en cada arranque). Si la persona cambia de modo desde la barra inferior o el menú de la cuenta («Cambiar a …»), se recuerda por id de cuenta (`modo_inicio_<id>` en `alerta_preferencias`) y se restaura solo si la cuenta todavía tiene ese rol; si no, se olvida. La primera vez que una cuenta con Cuadrilla y Ciudadano entra a Cuadrilla aparece «Entraste a tu sección de cuadrilla. Podés cambiar a Ciudadano desde el menú.».

Con más de un rol aparece la barra inferior para cambiar de modo. El menú de la cuenta tiene «Avisos en este teléfono»,
«Copia sin conexión» (toda cuenta con sesión, S32), «Aviso de privacidad» (abre
`https://alerta.devhooh.com/privacidad`), «Cerrar sesión» y «Eliminar mi cuenta». Las pantallas completas del modo Ciudadano (reporte, «Mis reportes», «Mis lugares») y del modo Cuadrilla (detalle, ejecución, cola) traen su propia barra
superior y la de la carcasa se oculta mientras se muestran (antes el reporte mostraba dos barras). Sin sesión solo se ve la pantalla
de ingreso: no se puede reportar sin iniciar sesión.

**Eliminar mi cuenta** (Play exige poder hacerlo desde la app): pide confirmación con el mismo texto que el panel web y
llama `DELETE /api/cuentas/yo`. Con el 204 borra la sesión local, olvida el dispositivo push (la API ya lo borró) y vuelve
al ingreso con «Tu cuenta fue eliminada.». Un 409 (última administradora), un 503 o la falta de red muestran el mensaje y
no tocan nada local. También se puede desde `https://alerta.devhooh.com/panel`.

## Modo claro y oscuro (S22)

Toda la app tiene modo claro y oscuro, como la web. El claro toma la paleta de «Turno en una pantalla»
(`design/alerta-crucena-movil-cuadrillas/02-turno-en-una-pantalla.html`) y el oscuro la de «Radar de calle»
(`design/alerta-crucena-movil-ciudadana/01-radar-de-calle.html`) y «Manos libres». Por defecto sigue al teléfono;
el botón sol/luna de la barra superior («Cambiar a modo claro» / «Cambiar a modo oscuro») fija la elección, que se
guarda en las preferencias de la app. `ui/theme/` tiene `AlertaTheme`, los colores de Material y `LocalAlertaColors`
(reporte, aviso, éxito, foco, paneles y chips sobre el mapa). Las pantallas de Cuadrilla siguen en oscuro hasta su
rediseño (T45c).

## Mapa

MapLibre Native con `https://maps.devhooh.com/styles/bright.json` en modo claro y
`https://maps.devhooh.com/styles/dark.json` en modo oscuro (las teselas son PMTiles del mismo servidor; al cambiar de
tema se recarga el estilo y las capas propias). La atribución «© OpenStreetMap contributors · © OpenMapTiles» se muestra siempre sobre el
mapa.

En modo oscuro todos los mapas de la app (Ciudadano, reporte, lugares, navegación y Cuadrilla en Turno y Manos libres;
todos usan `AlertaMap`) llevan el mismo ajuste que la Sala de la web (S35, `ajustarEstiloOscuroSala`): avenidas,
anillos y autopistas más claras y gruesas, y nombres de barrios (`suburb`, `neighbourhood`) más legibles. La app descarga
`dark.json` de maps.devhooh.com, lo ajusta en el teléfono (`map/EstiloOscuroSala.kt`, función pura JSON → JSON) y lo
carga con `Style.Builder().fromJson`; las teselas, letras e íconos siguen saliendo del servidor, que no se modifica
(D11). `map/EstiloMapaRepository.kt` guarda el estilo crudo en memoria y en la caché de la app
(`cache/mapa/estilo-oscuro.json`): durante 15 minutos no se vuelve a pedir; después se revalida con `If-None-Match`
(ETag) y, si la red falla, se usa la copia aunque esté vencida. Sin copia, o si la descarga, el ajuste o la carga del
JSON fallan, se carga la URL `https://maps.devhooh.com/styles/dark.json` tal cual. El modo claro no cambia. Las pruebas
usan copias de `map-server/styles/dark.json` y `bright.json` en `app/src/test/resources/map-styles/`.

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
`Idempotency-Key`: la API devuelve el mismo reporte (200, `Idempotent-Replayed: true`) a un reintento con la misma clave,
así que si la app muere entre el 201 y la escritura en Room el reintento no crea un duplicado. La foto se borra del teléfono al confirmarse.

**Mis reportes.** La cola local (pendientes y rechazados, con «Reintentar ahora» y «Descartar») más
`GET /api/incidentes/mios` con su estado en voseo (Pendiente, Validado, Derivado a … con su canal oficial,
Resuelto, Venció, No se publicó, Fusionado). Deslizar hacia abajo actualiza.

## Ruta segura (PT-24, S32)

Plan §5.2: destino con Photon (`https://maps.devhooh.com/photon/api`, sesgado a Santa Cruz, 400 ms de espera tras la
última tecla); ruta con `POST /api/rutas` (origen GPS, destino, `canal: "App"`, sin `osrm`): la API calcula con el grafo y
todas las restricciones vigentes. OSRM (`/osrm/route/v1/driving/…?overview=full&geometries=polyline6`, desde el teléfono y
sin la sesión) solo se usa para lo que queda fuera de la red.

**Regla de S32:** la app nunca muestra (primera ruta, recálculo, cambio automático, en cualquier modo) una ruta que pase por
un bloqueo vigente, dentro o fuera de la cobertura. Si no lo puede garantizar, no muestra ninguna ruta y dice «No pudimos
calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.» (`RouteMessages.NO_SAFE_ROUTE`).

- `motor: "grafo"` con `ruta`: la geometría que devuelve la API. `SinRuta`: «No hay ruta segura ahora. Probá más tarde.»,
  sin líneas. `FueraDeRed` sin OSRM: dice si es el origen o el destino.
- `FueraDeRed` con OSRM: se reenvía la línea de OSRM con `preferirGrafo: true` y la API cose el tramo de adentro con el
  grafo («Cobertura parcial · evita cortes en Santa Cruz»).
- **409 problem+json `codigo: "SinRutaSegura"`** (contrato C8), en el primer pedido o en el cosido: sin ruta y el mensaje de
  S32; nunca se consulta OSRM para reemplazarla.
- La línea de OSRM **nunca se muestra sin revisar**: si la API no responde (sin red, 502, 503 o 504), falla el pedido cosido
  o contesta `motor: "osrm"` sin geometría propia, la línea queda solo como candidata (`RouteOutcome.Error.uncheckedOsrm`,
  `verified = false`) y pasa por la copia sin conexión (`withLocalSafeFallback`, ver abajo). Sin copia, o si la copia no da
  una ruta segura: sin ruta y el mensaje de S32.
- «Ruta habitual · sin tramos afectados» solo para una ruta de OSRM revisada contra los bloqueos; una ruta sin revisar nunca
  llega a la tarjeta.
- Siempre se muestra la fecha de la instantánea OSM del grafo (`fechaInstantaneaOsm`).
- Al abrir «Elegí tu destino» aparecen primero «Tus lugares» (`GET /api/lugares`), filtrados por el texto (sin
  distinguir mayúsculas ni tildes); después, los resultados de Photon.

## Ruteo sin conexión (PT-62, D43, V39, S32)

Para **toda cuenta con sesión** (S32: la ciudadanía también calcula sin conexión; los endpoints de la copia quedan abiertos a
cualquier cuenta de Alerta con sesión, contrato C8). El código vive en el paquete `offline/` y lo usan «Ruta segura», la
navegación y el modo Cuadrilla: `OfflineRouter.route(origen, destino)` (ruta con la copia), `OfflineRouter.stitch(…)`
(línea de OSRM fuera de la red), `OfflineRouter.crossesBlock(línea)` y `OfflineCopySync` (descarga).

**Descarga** (`OfflineCopySync`, WorkManager `alerta-copia-sin-conexion` cada 30 minutos con red, más
`alerta-copia-sin-conexion-ahora` al entrar y con «Actualizar ahora»):

1. `GET /api/grafo/vigente` (metadatos: `idArchivoGrafo`, `idInstantanea`, `versionFormato`, `versionMotor`, `sha256`,
   `tamanoBytes`, `fechaInstantaneaOsm`).
2. `GET /api/grafo/vigente/archivo` **solo si cambió la suma** (o no hay copia). Se baja como flujo a un temporal calculando
   SHA-256; tienen que coincidir el tamaño, la suma, el `ETag` (`"<sha256>"`) y la versión de formato que lee
   `alerta-core` al cargarlo (`Graph.fromBytes`). Si no, se descarta.
3. `GET /api/restricciones/vigentes?geometria=true`, siempre completa: `desde` de la API filtra por vigencia, no por
   cambios, así que no hay consulta incremental. Tienen que ser del mismo grafo (`sha256`) y poder leerse (tipo, fechas,
   factor ≥ 1000). Cada restricción trae la línea de su tramo (`geometria`, GeoJSON) para revisar las líneas de OSRM.
4. Recién con todo verificado se reemplaza la copia de forma atómica. Si algo falla, **queda la copia anterior** y el error
   se muestra en «Copia sin conexión»; sin red, 429 o 5xx se reintenta solo (hasta 5 veces por pedido).

La copia vive en almacenamiento privado (`files/ruteo-sin-conexion/`: `grafo-<sha256>.graph` y `copia.json` con los
metadatos, las restricciones, `generadoEn` y las horas de descarga), fuera de las copias de seguridad
(`data_extraction_rules.xml`). Al cerrar sesión se cancela la descarga y se borra la copia.

**Cálculo** (`AlertaCoreOfflineRouter`): `alerta-core` por UniFFI con las mismas opciones que `POST /api/rutas`: A*, ajuste
de origen y destino a la red a 250 m o menos (`Ruteo__MaxAjusteMetros` por defecto), todas las restricciones de la copia
aplicadas según la hora del teléfono (`desde ≤ t < hasta`; un bloqueo evita el tramo, una penalización multiplica su costo
por `factor / 1000`) y la misma respuesta (geometría, `distanciaM`, `duracionS`, `tramos`). La tarjeta dice «Sin conexión:
la calculó este teléfono con la copia guardada.» y «Restricciones al <fecha y hora>» (`generadoEn`, hora de Santa Cruz).

**OSRM fuera de la red** (`OfflineStitch`, la regla de `RuteoHibrido` de la API): si el origen o el destino quedan fuera de
la red, la línea de OSRM (densificada cada 150 m) se usa solo afuera; desde el primer punto que se ajusta a un tramo no
bloqueado hasta el último, calcula el motor del teléfono con las restricciones guardadas. Lo que queda de OSRM se revisa
contra los bloqueos vigentes de la copia (`BlockCrossing`, la regla de `CruceRestricciones` de la API: cruza el interior
del tramo o corre a 15 m o menos casi paralela). Si pasa por un bloqueo, si el motor no puede calcular el tramo de adentro
o si a algún bloqueo vigente le falta la geometría (copia vieja), no hay ruta: mensaje de S32. Una línea de OSRM que no
entra a la red se muestra solo si no pasa por ningún bloqueo guardado, con «Sin cobertura de incidentes».

Sin copia (o el motor falla): sin ruta y el mensaje de S32. Nunca se muestra la línea cruda de OSRM.

**«Copia sin conexión»** (menú de la cuenta): versión del grafo (archivo, instantánea, formato, motor), fecha de la red
vial de OpenStreetMap, «Restricciones al …» con su cantidad, tamaño, horas de descarga, último error y «Actualizar ahora»
(si no hay señal, queda programada para cuando vuelva).

**V39** (misma ruta que la API con el mismo grafo y las mismas restricciones), con las consultas `route_points` A* de
`engine/fixtures/equivalence` (la API usa el mismo `alerta-core` por alerta-ffi; equivalencia .NET 61/61):

- En la JVM, `OfflineRouteEquivalenceTest`: cada caso pasa por la descarga real (servidor simulado), se corta la red y se
  compara la ruta con la que arma la API. Necesita `libalerta_uniffi` del host (`cargo build --release -p alerta-uniffi`,
  paso 1b); sin ella se salta con el aviso.
- En el dispositivo, `OfflineRouteOnDeviceTest` (`./gradlew :app:connectedDebugAndroidTest`), con la `.so` del APK.

## Lugares guardados (PT-24)

«Mis lugares», desde el mapa ciudadano. Todo pasa por `/api/lugares` (`backend/docs/notificaciones.md`); la app no
guarda lugares propios.

- Lista del más antiguo al más nuevo con «Guardaste N de M lugares.» (`maximo` del servidor), «Recibir avisos» y
  borrar (con confirmación).
- Alta con nombre (hasta 100 caracteres) y punto: «Usar mi ubicación» (GPS; pide el permiso al tocarlo) o moviendo el
  mapa bajo el pin. Como en el reporte, el punto solo cuenta después del GPS o de un gesto de la persona, nunca el centro
  inicial. «Recibir avisos» viene activado.
- El límite por cuenta es del servidor: su 409 («Ya guardaste N lugares, el máximo. Borrá uno para guardar otro.») y
  los 400 se muestran tal cual.
- **Editar un lugar guardado:** cambiar el nombre o «Recibir avisos» llama a `PATCH /api/lugares/{id}`, conservando el mismo `id`, la ubicación y el orden en la lista.

## Avisos push (PT-28, PT-47)

Firebase Cloud Messaging **solo si existe `app/google-services.json`** (el proyecto de Firebase todavía no existe, T3).
`app/build.gradle.kts` lo detecta al configurar:

| | Sin `app/google-services.json` | Con `app/google-services.json` |
|---|---|---|
| Plugin `com.google.gms.google-services` | No se aplica | Se aplica |
| Dependencias | Sin Firebase | `firebase-messaging` (BOM) |
| Código | `src/pushNone` (`NoPushTokenSource`) | `src/pushFcm` (`FcmPushTokenSource`, `AlertaMessagingService`) |
| Manifiesto | Sin servicio de FCM (`POST_NOTIFICATIONS` está igual, para la notificación del turno) | `src/pushFcm/AndroidManifest.xml`: permiso, servicio y canal por defecto |
| `BuildConfig.PUSH_FCM` | `false` | `true` |
| «Avisos en este teléfono» | «Avisos push no configurados» | Estado del registro y ajustes |

No hay *flavors*: hay una sola variante `debug` y una sola `release`; el archivo decide cuál de los dos juegos de código
entra. Para activar FCM, copiá el `google-services.json` de la app Android `com.visordatossig.alerta` del proyecto de
Firebase en `alerta-crusena/app/` (en CI, desde un secreto) y volvé a compilar.

Con FCM:

- **Registro:** con sesión, WorkManager (`alerta-registro-push`, con red, espera exponencial, hasta 8 intentos) pide el
  token y llama `POST /api/push/dispositivos` (`plataforma: "Android"`). La app guarda solo el `id` del servidor (nunca
  el token). Cuando FCM cambia el token (`onNewToken`) se registra otra vez; un token conocido responde 200 con el mismo
  `id`.
- **Validadores (PT-47):** en «Avisos en este teléfono», el rol `Validador` ve «Avisarme de cada reporte nuevo para
  revisar» (`avisosPendientes`, por dispositivo). La elección se conserva cuando cambia el token; otra cuenta en el mismo
  teléfono empieza sin el aviso.
- **Cerrar sesión:** `DELETE /api/push/dispositivos/{id}` con la sesión todavía vigente, y después
  `POST /api/auth/alerta/logout` con `{ refreshToken, idDispositivo }`, así la API también lo da de baja si el DELETE no
  llegó. Sin dispositivo registrado, el logout va sin `idDispositivo`. El `id` local se borra aunque no haya red.
- **Canal y permiso:** canal «Avisos de Alerta Cruceña» (`alerta-avisos`, importancia alta). En Android 13+, al entrar
  con sesión y una sola vez por instalación, la app explica para qué sirven los avisos («¿Te avisamos en este teléfono?»).
  Recién con «Activar avisos» pide `POST_NOTIFICATIONS`; «Ahora no» no vuelve a preguntar y se activa desde «Avisos en
  este teléfono» (o los ajustes del sistema). Clave `permiso_avisos_pedido` en `alerta_preferencias`.
- **Tocar un aviso:** los datos del mensaje son `tipo` e `idIncidente` (sin coordenadas). `IncidenteCerca` abre el mapa
  ciudadano: la app busca el incidente en el mapa público alrededor de cada lugar guardado con avisos y lo selecciona; si
  ya no está publicado, dice «Ese incidente ya no está en el mapa: puede que se haya resuelto o vencido.».
  `ReportePendiente` abre el detalle en el modo Validador. `CambioEstadoReporte` (T29: `tipo`, `idIncidente`, `estado`)
  abre «Mis reportes» del modo Ciudadano, vuelve a leer `GET /api/incidentes/mios` y resalta ese reporte (si no está:
  «No encontramos ese reporte en tu lista. Deslizá hacia abajo para actualizar.»). `OrdenAsignada` (`idOrden`,
  `idIncidente`) abre la sección de cuadrilla con sus órdenes; `AlertaLluvia` (`idAlerta` numérico) abre el mapa
  ciudadano. Con la app abierta o cerrada viajan los mismos extras: `tipo`, `idIncidente`, `idOrden`, `idAlerta`. Un `idIncidente` que no es un GUID se ignora. Sin FCM no llega ningún aviso: nada cambia.

### Sin analítica (D37)

- Todas las configuraciones excluyen `firebase-analytics`, `firebase-analytics-ktx` y los módulos
  `play-services-measurement*`.
- `./gradlew :app:checkNoAnalyticsDependencies` (también corre con `check` y antes de cada `release`) falla si aparece un
  módulo de analítica en `debugRuntimeClasspath`, `releaseRuntimeClasspath` o en `pushFcmDependencyCheck`, que resuelve
  el árbol de FCM aunque la compilación no tenga `google-services.json`.
- Revisión manual: `./gradlew :app:dependencies --configuration releaseRuntimeClasspath | grep -i analytics` no devuelve
  nada, con y sin `google-services.json`.
- El manifiesto de FCM apaga la exportación de métricas de entrega a BigQuery.

## Cuadrilla (PT-27)

Solo visible para cuentas con rol `Cuadrilla`. Un mismo diseño en modo claro (paleta de 02) y oscuro (paleta de 01/03) con dos modos que la persona elige y se recuerdan (`cuadrilla_modo` en `alerta_preferencias`): **Turno en una pantalla** (02) y **Manos libres** (03: una orden por pantalla, tipografía grande, botones ≥ 96–148 dp, vibración en acciones clave).

- **Órdenes propias:** `GET /api/cuadrillas/mis-ordenes` (abiertas: `Asignada` y `Observada`) y detalle `GET /api/cuadrillas/ordenes/{id}`. Un 403 o 404 (orden ajena, reasignada o eliminada) la quita de la lista y muestra el mensaje del servidor.
- **Mapa y ruta segura:** reutiliza `AlertaMap`, `RouteRepository` y el respaldo sin conexión `CopyOfflineRouteFallback` (PT-62, S32) mostrando la hora de la copia de restricciones («Restricciones al …»).
- **Turno con GPS (S29, D1):** «Iniciar turno» / «Terminar turno» en los dos modos; mientras dura, la Sala ve la posición de la cuadrilla. Ver «Turno y ubicación (S29, D1)».
- **Ejecución y cola sin conexión:** `POST /api/cuadrillas/ordenes/{id}/ejecutar` (`multipart/form-data` con `resultado` en `Resuelto`, `NoResuelto`, `Observado`, `observacion?`, `lat`/`lon`, `fechaDispositivo` ISO 8601 con zona horaria y `foto?` achicada sin EXIF). Cada ejecución se guarda primero en Room (`alerta-crucena.db`, tabla `ejecuciones_pendientes`, migración 1→2) con una sola clave UUID en `Idempotency-Key` que se repite en cada reintento de WorkManager (`alerta-envio-ejecuciones`, con red y espera exponencial). Tanto `201` como `200` (`Idempotent-Replayed: true`) la marcan enviada una sola vez y borran la foto local; `400`, `403`, `404`, `409` y `422` no se reintentan.

## Turno y ubicación (S29, D1)

Fase 5 de `docs/fair/PLAN_SALA_SITUACION.md` y contrato C7: la Sala de situación ve dónde está cada cuadrilla **solo
mientras su turno está iniciado**, también con la pantalla apagada (D1). Código en el paquete `turno/` (lógica pura en
`TurnoController`, con pruebas en la JVM) y la tarjeta del turno en `ui/cuadrilla/TurnoGps.kt` (`TurnoViewModel`).

- **Dónde:** tarjeta del turno en «Turno en una pantalla» (hoja «Órdenes de hoy») y en «Manos libres» (botones grandes),
  con el estado: «Turno sin iniciar», «Buscando tu ubicación…», «Última posición enviada a las HH:MM.» o «Sin conexión:
  enviamos tu última posición al volver la señal.».
- **Antes de iniciar:** «Iniciar turno» abre «Antes de iniciar el turno», que explica qué se comparte (posición,
  precisión, rumbo y velocidad cada 15 s, y cuántas ejecuciones hay sin enviar), con quién (solo el equipo de la Sala:
  validadores y administración) y cuándo (solo durante el turno, también con la pantalla apagada). Recién con
  «Entendido, iniciar turno» se piden la ubicación precisa (`ACCESS_FINE_LOCATION`) y, en Android 13+,
  `POST_NOTIFICATIONS`. Sin ubicación precisa el turno no empieza. **No se pide `ACCESS_BACKGROUND_LOCATION`:** el servicio
  se inicia con la app a la vista y usa el permiso «mientras se usa la app».
- **Durante el turno:** servicio en primer plano `TurnoService` de tipo `location` con la notificación fija «Compartiendo
  ubicación del turno» (canal «Turno de cuadrilla», `alerta-turno`) y la acción «Terminar turno». Cada 15 s manda la
  posición más nueva del GPS (FusedLocationProvider, alta precisión) a `POST /api/cuadrillas/posicion`: `lat`, `lon`,
  `precisionM`, `rumboGrados` y `velocidadMs` (solo si el teléfono los informa), `fechaDispositivo` (hora de la medición,
  ISO 8601 con el desfase del teléfono), `ejecucionesEnCola` (filas pendientes de `ejecuciones_pendientes` en Room) y
  `turno: "activo"`. Un punto que ya se mandó no se repite.
- **Sin conexión:** no se acumulan puntos; queda solo el último y se manda al volver la red. Un punto de más de 2 minutos
  se descarta (no se manda una posición vieja como si fuera actual). 429 y 5xx se tratan igual que la falta de red; un 400
  descarta ese punto y el turno sigue.
- **Terminar:** «Terminar turno» (en la tarjeta o en la notificación) detiene el servicio y manda `turno: "fin"` con la
  última posición y la hora del momento. Si no hay red, el `fin` queda guardado y WorkManager (`alerta-turno-fin`, con red,
  espera exponencial) lo reintenta; uno de más de 12 h se descarta (la API ya no muestra la cuadrilla).
- **401:** se detiene el turno y se muestra «Tu sesión venció y dejamos de compartir tu ubicación. Ingresá de nuevo para
  iniciar otro turno.». **403** (la cuenta ya no tiene el rol Cuadrilla): se detiene con «Tu cuenta ya no tiene el rol
  Cuadrilla: terminamos el turno y dejamos de compartir tu ubicación.».
- **Fin automático:** «Cerrar sesión» manda el `fin` antes de borrar la sesión; si la sesión se borra por otra causa
  (cuenta eliminada, renovación rechazada) o la cuenta pierde el rol Cuadrilla en `GET /api/cuentas/yo`, el turno termina
  sin `fin` (ya no hay permiso para mandarlo).
- **Muerte del proceso:** el turno se guarda en `alerta_turno` (preferencias privadas, fuera de las copias de seguridad):
  la cuenta, la hora de inicio, la última posición enviada (para el `fin`) y un `fin` pendiente. Si el sistema mata la app,
  reinicia el servicio cuando puede; si no (Android 14+ no deja volver al primer plano desde segundo plano sin ubicación en
  segundo plano), al volver a abrir la app se levanta de nuevo con su notificación. Un turno guardado de otra cuenta, o de
  una cuenta sin el rol, se descarta.

## Validador (PT-25)

- Bandejas «Pendientes» (`GET /api/incidentes?estado=Pendiente`) y «Validados» (`estado=Validado,Derivado`), con
  pull-to-refresh (sin tiempo real en el teléfono) y el aviso de restricciones sin re-mapear.
- Detalle con la foto (`GET /api/incidentes/{id}/foto`, solo equipo), descripción, tramos sugeridos y sugerencia de
  fusión.
- Validar: tipo corregible y vigencia; por defecto viaja vacío y la API aplica la vigencia del tipo (D31); si se
  cambia, `vigenciaHoras` (más de 0 y hasta 8760); «Hasta resolver» solo en los tipos que lo admiten.
- Rechazar (motivo opcional), fusionar con la sugerencia de la API, derivar, resolver. Los 409 muestran el mensaje
  de la API.
- Derivar elige entre las entidades activas de `GET /api/entidades/activas` (Validador o Administrador). Sin entidades
  cargadas, la app dice que una persona administradora las carga desde el panel.

## Permisos

Ubicación (fina o aproximada) y cámara, pedidos al usarlos. Sin permiso de ubicación, la ruta no se calcula («Activá
la ubicación…») y el punto del reporte o del lugar se elige en el mapa.

| Permiso | Para qué | Cuándo se pide |
|---|---|---|
| `ACCESS_FINE_LOCATION`, `ACCESS_COARSE_LOCATION` | Reporte, ruta, navegación, lugares y turno de cuadrilla (el turno exige la precisa) | Al usarlos; el turno, después de «Antes de iniciar el turno» |
| `CAMERA` | Foto del reporte y de la ejecución | Al sacar la foto |
| `POST_NOTIFICATIONS` (Android 13+) | Avisos push (solo con FCM) y notificación del turno | Al ofrecer los avisos, o al iniciar el turno |
| `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_LOCATION` | Servicio en primer plano `TurnoService` (tipo `location`) del turno de cuadrilla | No se piden (se otorgan al instalar) |

La app **no** declara ni pide `ACCESS_BACKGROUND_LOCATION`: el turno usa un servicio en primer plano iniciado con la app a
la vista (ver «Turno y ubicación (S29, D1)»).
