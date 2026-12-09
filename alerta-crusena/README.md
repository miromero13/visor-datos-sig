# Alerta Cruceña — app Android

App Android de Alerta Cruceña (Etapa 6 de `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`). Proyecto Gradle
propio, separado de `mobile/` (GeoIT Operaciones, que no cambia).

| | |
|---|---|
| Módulo | `:app`, `applicationId` `com.visordatossig.alerta`, nombre «Alerta Cruceña» |
| Plataforma | minSdk 26, targetSdk/compileSdk 35, Java 17, ABI `arm64-v8a`, `armeabi-v7a`, `x86_64` |
| Stack | Kotlin 2.0, Jetpack Compose, Hilt, Navigation Compose, Retrofit/OkHttp, Room, WorkManager, MapLibre Native, Credential Manager + Google ID, Tink |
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
| `Ciudadano` | Mapa con «¿A dónde vas?» (03 Ruta segura) y botón «Reportar» siempre visible (01 Radar de calle) | Mapa listo; reporte (PT-23) y ruta segura (PT-24) pendientes |
| `Validador` | Pendientes cercanos | Marcador (PT-25) |
| `Cuadrilla` | 01 Modo misión, con botones grandes de 03 Manos libres | Marcador (PT-27) |
| `Administrador` | Administración | Marcador |

Con más de un rol aparece la barra inferior para cambiar de modo. Sin sesión solo se ve la pantalla
de ingreso: no se puede reportar sin iniciar sesión.

## Mapa

MapLibre Native con `https://maps.devhooh.com/styles/bright.json` (las teselas son PMTiles del mismo
servidor). La atribución «© OpenStreetMap contributors · © OpenMapTiles» se muestra siempre sobre el
mapa.
