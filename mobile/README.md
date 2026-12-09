# GeoIT Operaciones — app Android (módulo de agua)

App Android de las cuadrillas del módulo de agua de VisorDatosSIG: inicio de sesión con usuario local, lista y detalle
de tareas de corte y reconexión, evidencia con cámara, ubicación y sincronización con `/api/mobile/*` de la API
(`backend/`). Proyecto Gradle propio (`rootProject` `VisorDatosSigOperaciones`), separado de la app Alerta Cruceña
(`alerta-crusena/`). Esta app sigue funcionando sin cambios: solo recibe correcciones de seguridad.

| | |
|---|---|
| Módulo | `:app`, `applicationId` `com.visordatossig.operaciones` |
| Plataforma | minSdk 26, targetSdk/compileSdk 35, Java 17 |
| Stack | Kotlin, Jetpack Compose, Hilt, Navigation Compose, Retrofit/OkHttp, Room, DataStore, WorkManager, CameraX, Coil, Play Services Location, ML Kit (reconocimiento de texto) |
| API | Por defecto `https://api-visordatossig.devhooh.com/`; la dirección del servidor se cambia dentro de la app (se guarda en DataStore) |

## Requisitos

- JDK 17 (`JAVA_HOME=$(/usr/libexec/java_home -v 17)` en macOS).
- Android SDK con la plataforma 35 (`ANDROID_HOME` o `sdk.dir` en `mobile/local.properties`, que no se versiona).

## Compilar y probar

```sh
cd mobile
./gradlew :app:testDebugUnitTest      # pruebas en la JVM
./gradlew :app:assembleDebug          # app/build/outputs/apk/debug/app-debug.apk
./gradlew :app:installDebug           # en un emulador o teléfono conectado
```

Sin Docker (S7). CI corre las pruebas unitarias en `.github/workflows/ci.yml`.

## Variables de entorno

La compilación (`app/build.gradle.kts`, `settings.gradle.kts`) no lee variables propias ni `BuildConfig` desde el
entorno; la app tampoco. Solo las herramientas:

```bash
# --- Herramientas ---
# JDK 17 para Gradle. Obligatoria si el java por defecto no es 17; sin valor por defecto. No es secreto.
export JAVA_HOME="$(/usr/libexec/java_home -v 17)"
# Android SDK con la plataforma 35. Obligatoria si no está sdk.dir en local.properties; sin valor por defecto.
# No es secreto.
export ANDROID_HOME=<ruta-al-android-sdk>
```
