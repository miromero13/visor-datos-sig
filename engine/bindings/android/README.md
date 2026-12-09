# Enlace Android de `alerta-core` (PT-58)

Biblioteca Android `alerta-core-android` (AAR) con los bindings Kotlin que genera UniFFI
desde `engine/alerta-uniffi` y `libalerta_uniffi.so` para `arm64-v8a`, `armeabi-v7a` y
`x86_64`. Paquete Kotlin: `com.visordatossig.alerta.core`. Versiones de AGP y Kotlin
alineadas con la app `alerta-crusena/` (AGP 8.7.2, Kotlin 2.0.21, `minSdk` 26, Java 17).

| Ruta | Contenido |
|---|---|
| `alerta-core-android/src/main/kotlin/…/alerta_uniffi.kt` | Bindings generados (versionados; CI exige que estén al día). No editar a mano. |
| `alerta-core-android/src/main/jniLibs/<abi>/` | `.so` de `cargo ndk` (no versionadas). |
| `alerta-core-jvm-test/` | Compila los mismos bindings contra JNA de escritorio y corre la suite de equivalencia V38 contra la biblioteca del host. |
| `equivalence-shared/kotlin/` | Ejecución de las consultas V38 (`run`), compartida por la prueba en la JVM y la prueba en el dispositivo de `alerta-crusena/app`. |

## API (igual a .NET y WASM)

```kotlin
val graph = Graph.fromBytes(bytes)                     // AlertaException.Format si es inválido
val rs = graph.restrictions(listOf(Restriction(60, RestrictionKind.Bloqueo, desde, hasta)), t)
when (val r = graph.routePoints(origen, destino, 5_000u, Algorithm.A_STAR, rs)) {
    is RouteOutcome.Found -> r.route.geometry               // List<Coord> en orden de recorrido; también traversed, segments
    RouteOutcome.SinRuta -> …
    is RouteOutcome.OrigenFueraDeRed -> r.nearestCm         // UInt?: distancia al tramo más cercano
    is RouteOutcome.DestinoFueraDeRed -> r.nearestCm
}
graph.snap(punto, 2_000u)                              // SnapOutcome.Found | FueraDeRed(nearestCm)
graph.accessibility(origenesOsm, puntos, 5_000u, 9u, rs) // List<CellAccess>, ordenada por celda
dbscan(puntos, 15.0, 3u)                               // List<UInt?>, null = ruido
```

`Graph` y `Restrictions` son `AutoCloseable` (liberan la memoria de Rust con `close()`);
`Restrictions` solo vale para el grafo que la creó (`AlertaException.GraphMismatch`). Un
pánico de Rust llega como `InternalException`, nunca aborta el proceso.

## Comandos (desde `engine/`)

```sh
# .so por ABI para el AAR
cargo ndk -t arm64-v8a -t armeabi-v7a -t x86_64 -P 26 \
  -o bindings/android/alerta-core-android/src/main/jniLibs build --release --locked -p alerta-uniffi

# Regenerar los bindings Kotlin (modo biblioteca, desde la biblioteca del host)
cargo build --release --locked -p alerta-uniffi
cargo run --locked -p alerta-uniffi --features cli --bin uniffi-bindgen -- generate \
  --library target/release/libalerta_uniffi.dylib --language kotlin --no-format \
  --out-dir bindings/android/alerta-core-android/src/main/kotlin      # .so en Linux

# Suite de equivalencia en la JVM (JNA carga engine/target/release/libalerta_uniffi.*)
cd bindings/android && ./gradlew :alerta-core-jvm-test:test

# AAR
cd bindings/android && ./gradlew :alerta-core-android:assembleRelease
```

Las `.so` de `cargo ndk` no van sin símbolos; AGP las recorta al empaquetar el APK.

## Uso desde la app (Etapa 6)

La app Alerta Cruceña (`alerta-crusena/`, proyecto Gradle propio; `mobile/` no lo usa) incluye este
proyecto como build compuesto (`includeBuild("../engine/bindings/android")` en
`alerta-crusena/settings.gradle.kts`) y sustituye la coordenada
`com.visordatossig.alerta:alerta-core-android` por `:alerta-core-android`: se compila desde el código
fuente, sin AAR prebuilt. Las `.so` tienen que existir antes de armar el release de la app
(`checkAlertaCoreNativeLibs` lo exige); en debug solo se avisa.

Prueba en el dispositivo (V38): `EquivalenceOnDeviceTest` en `alerta-crusena/app/src/androidTest`
carga los `.graph` y `.json` de `engine/fixtures/equivalence` como assets de la prueba.

```sh
cd alerta-crusena && ./gradlew :app:connectedDebugAndroidTest   # con un emulador x86_64 o un dispositivo
```

## Variables de entorno

```bash
# --- Compilación ---
# NDK que usa cargo ndk para las .so por ABI. Obligatoria para cargo ndk si no lo encuentra solo; sin valor por
# defecto. No es secreto.
export ANDROID_NDK_HOME=<ruta-al-ndk>
# Android SDK para el AAR (alerta-core-android). Obligatoria si no está sdk.dir en local.properties; sin valor por
# defecto. No es secreto.
export ANDROID_HOME=<ruta-al-android-sdk>
# JDK 17 para Gradle. Obligatoria si el java por defecto no es 17; sin valor por defecto. No es secreto.
export JAVA_HOME="$(/usr/libexec/java_home -v 17)"

# --- Pruebas en la JVM (alerta-core-jvm-test) ---
# Carpeta con libalerta_uniffi del host que carga JNA (propiedad de Gradle alertaNativeDir; también -PalertaNativeDir=…).
# Opcional; por defecto engine/target/release. No es secreto.
export ORG_GRADLE_PROJECT_alertaNativeDir=<ruta-a-engine/target/release>
# Carpeta de los casos de equivalencia V38. Opcional; por defecto engine/fixtures/equivalence. No es secreto.
export ALERTA_FIXTURES_DIR=<ruta-a-engine/fixtures/equivalence>
```
