import org.gradle.api.artifacts.component.ModuleComponentIdentifier
import org.gradle.api.attributes.Attribute
import java.util.Properties

// Alerta Cruceña (Etapa 6, PT-22): app propia con su applicationId, en su propio proyecto Gradle (alerta-crusena/);
// no comparte código ni build con GeoIT Operaciones (mobile/).
plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
    alias(libs.plugins.ksp)
    alias(libs.plugins.hilt.android)
}

// Avisos push (PT-28, PT-47): Firebase Cloud Messaging solo si existe app/google-services.json (el proyecto de Firebase
// todavía no existe, T3). Sin el archivo no se aplica el plugin de google-services ni entra FCM: la app compila y anda sin
// push (src/pushNone) y Ajustes dice «Avisos push no configurados». Con el archivo: plugin, firebase-messaging y src/pushFcm.
val pushFcmEnabled = file("google-services.json").isFile
if (pushFcmEnabled) apply(plugin = "com.google.gms.google-services")

// Configuración local (solo nombres en el repositorio). Orden: -P / ~/.gradle/gradle.properties, alerta-crusena/local.properties,
// variable de entorno.
val localProperties = Properties().apply {
    val file = rootProject.file("local.properties")
    if (file.isFile) file.inputStream().use(::load)
}

fun configValue(name: String, environment: String): String? =
    (findProperty(name) as String?)?.trim()?.takeIf { it.isNotEmpty() }
        ?: localProperties.getProperty(name)?.trim()?.takeIf { it.isNotEmpty() }
        ?: System.getenv(environment)?.trim()?.takeIf { it.isNotEmpty() }

fun String.withTrailingSlash(): String = if (endsWith("/")) this else "$this/"

fun String.asBuildConfigString(): String = "\"" + replace("\\", "\\\\").replace("\"", "\\\"") + "\""

val releaseApiBaseUrl = "https://api-alerta.devhooh.com/"
// Por defecto, el emulador apunta a la API local de launchSettings.json (http://localhost:5000 del host = 10.0.2.2).
// Solo debug permite HTTP (src/debug/res/xml).
val debugApiBaseUrl = (configValue("alerta.apiBaseUrl.debug", "ALERTA_API_BASE_URL_DEBUG") ?: "http://10.0.2.2:5000/").withTrailingSlash()
// ID de cliente OAuth *web* del proyecto de Google Cloud (audiencia del ID token). Vacío = "Inicio con Google no configurado".
val googleWebClientId = configValue("alerta.googleWebClientId", "ALERTA_GOOGLE_WEB_CLIENT_ID") ?: ""

// Pruebas en la JVM con el motor real (V39): carpeta de libalerta_uniffi del host (propiedad alertaNativeDir, como en
// engine/bindings/android; por defecto engine/target/release) y casos de equivalencia del motor.
val alertaHostNativeDir: File = (findProperty("alertaNativeDir") as String?)?.trim()?.takeIf { it.isNotEmpty() }?.let { file(it) }
    ?: rootProject.file("../engine/target/release")
val alertaFixturesDir: File = rootProject.file("../engine/fixtures/equivalence")

// Versión para Play (T32): versionCode entero creciente (cada AAB que se sube a Play necesita uno mayor) y versionName.
val alertaVersionCode: Int = configValue("alerta.versionCode", "ALERTA_VERSION_CODE")?.let { raw ->
    raw.toIntOrNull()?.takeIf { it in 1..2_100_000_000 }
        ?: throw GradleException("alerta.versionCode (ALERTA_VERSION_CODE) tiene que ser un entero de 1 a 2100000000; vale «$raw».")
} ?: 1
val alertaVersionName: String = configValue("alerta.versionName", "ALERTA_VERSION_NAME") ?: "0.1.0"

// Firma del release (T32, Etapa 11: claves fuera del repositorio). Las cuatro vienen de -P, ~/.gradle/gradle.properties,
// local.properties o el entorno; nunca de un archivo versionado. Sin ninguna, bundleRelease/assembleRelease dejan el AAB y el
// APK sin firmar (Play App Signing firma con la clave de subida que se configure en CI). Con algunas y no todas, falla.
val releaseSigningNames = linkedMapOf(
    "alerta.release.storeFile" to "ALERTA_RELEASE_STORE_FILE",
    "alerta.release.storePassword" to "ALERTA_RELEASE_STORE_PASSWORD",
    "alerta.release.keyAlias" to "ALERTA_RELEASE_KEY_ALIAS",
    "alerta.release.keyPassword" to "ALERTA_RELEASE_KEY_PASSWORD",
)
val releaseSigningValues: Map<String, String?> = releaseSigningNames.mapValues { (name, env) -> configValue(name, env) }
val releaseSigningConfigured: Boolean = releaseSigningValues.values.any { it != null }.also { anySet ->
    if (!anySet) return@also
    val missing = releaseSigningValues.filterValues { it == null }.keys.map { "$it (${releaseSigningNames[it]})" }
    if (missing.isNotEmpty()) throw GradleException("Firma del release incompleta: falta ${missing.joinToString()}.")
}
val releaseStoreFile: File? = releaseSigningValues["alerta.release.storeFile"]?.let { path ->
    file(path).also { if (!it.isFile) throw GradleException("alerta.release.storeFile (ALERTA_RELEASE_STORE_FILE) no apunta a un archivo.") }
}

// Pruebas en el dispositivo contra el código minificado con R8 (T32): -Palerta.testBuildType=minified y
// :app:connectedMinifiedAndroidTest. Por defecto, debug.
val alertaTestBuildType: String = configValue("alerta.testBuildType", "ALERTA_TEST_BUILD_TYPE") ?: "debug"

android {
    namespace = "com.visordatossig.alerta"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.visordatossig.alerta"
        minSdk = 26
        targetSdk = 35
        versionCode = alertaVersionCode
        versionName = alertaVersionName

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        vectorDrawables {
            useSupportLibrary = true
        }
        // Las mismas ABI que libalerta_uniffi.so (cargo ndk): sin esto MapLibre y JNA suman x86/armeabi/mips y un
        // dispositivo x86 instalaría la app sin el motor.
        ndk {
            abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64")
        }

        buildConfigField("String", "GOOGLE_WEB_CLIENT_ID", googleWebClientId.asBuildConfigString())
        buildConfigField("String", "MAP_SERVER_URL", "https://maps.devhooh.com/".asBuildConfigString())
        buildConfigField("String", "MAP_STYLE_URL", "https://maps.devhooh.com/styles/bright.json".asBuildConfigString())
        // Avisos push: true solo si la compilación tiene app/google-services.json (FCM).
        buildConfigField("boolean", "PUSH_FCM", pushFcmEnabled.toString())
    }

    signingConfigs {
        if (releaseSigningConfigured) {
            create("release") {
                storeFile = releaseStoreFile
                storePassword = releaseSigningValues["alerta.release.storePassword"]
                keyAlias = releaseSigningValues["alerta.release.keyAlias"]
                keyPassword = releaseSigningValues["alerta.release.keyPassword"]
            }
        }
    }

    testBuildType = alertaTestBuildType

    buildTypes {
        debug {
            buildConfigField("String", "API_BASE_URL", debugApiBaseUrl.asBuildConfigString())
        }
        release {
            buildConfigField("String", "API_BASE_URL", releaseApiBaseUrl.asBuildConfigString())
            // R8 (modo completo de AGP 8) y recursos sin usar fuera: reglas propias en proguard-rules.pro; las de UniFFI/JNA
            // vienen de alerta-core-android (consumer-rules.pro) y las de Retrofit, OkHttp, kotlinx.serialization, Room,
            // Hilt, WorkManager, MapLibre y Tink, de cada biblioteca.
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
            if (releaseSigningConfigured) signingConfig = signingConfigs.getByName("release")
        }
        // Igual que release (R8, recursos, API de producción, solo HTTPS) pero firmado con la clave de debug, para instalarlo
        // en un emulador y correr las pruebas del dispositivo sobre el código minificado (README, «Compilación minificada»).
        // Nunca se publica. proguard-minified-tests.pro solo conserva lo que llaman las pruebas del dispositivo.
        create("minified") {
            initWith(getByName("release"))
            signingConfig = signingConfigs.getByName("debug")
            matchingFallbacks += "release"
            proguardFiles("proguard-minified-tests.pro")
        }
    }

    sourceSets {
        getByName("main") {
            java.srcDir(if (pushFcmEnabled) "src/pushFcm/java" else "src/pushNone/java")
        }
        if (pushFcmEnabled) {
            // Servicio de FCM, canal por defecto y POST_NOTIFICATIONS. Va como manifiesto de cada tipo de compilación
            // (src/debug y src/release no tienen manifiesto propio; si algún día lo tienen, sumar estas entradas ahí).
            getByName("debug").manifest.srcFile("src/pushFcm/AndroidManifest.xml")
            getByName("release").manifest.srcFile("src/pushFcm/AndroidManifest.xml")
            getByName("minified").manifest.srcFile("src/pushFcm/AndroidManifest.xml")
        }
        getByName("androidTest") {
            // V38 en el dispositivo: los mismos casos que .NET, WASM y la JVM, sin copiarlos.
            assets.srcDir(rootProject.file("../engine/fixtures/equivalence"))
            java.srcDir(rootProject.file("../engine/bindings/android/equivalence-shared/kotlin"))
            // V39: casos de la ruta sin conexión compartidos con la prueba en la JVM.
            java.srcDir("src/sharedTest/java")
        }
        getByName("test") {
            java.srcDir("src/sharedTest/java")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
        }
    }

    testOptions {
        unitTests.isReturnDefaultValues = true
        // V39 en la JVM: JNA carga libalerta_uniffi del host (cd engine && cargo build --release -p alerta-uniffi) y lee los
        // casos de engine/fixtures/equivalence. Sin la biblioteca del host esas pruebas se saltan (Assume) con el aviso.
        unitTests.all { test ->
            test.systemProperty("jna.library.path", alertaHostNativeDir.absolutePath)
            test.systemProperty("alerta.fixtures.dir", alertaFixturesDir.absolutePath)
            test.inputs.dir(alertaFixturesDir).withPropertyName("alertaFixtures")
        }
    }
}

// Las .so de alerta-core no se versionan (cargo ndk, ver engine/bindings/android/README.md). Un release sin ellas
// fallaría al calcular rutas sin conexión, así que no se arma; debug solo avisa.
val alertaCoreJniLibs = rootProject.file("../engine/bindings/android/alerta-core-android/src/main/jniLibs")
val alertaCoreAbis = listOf("arm64-v8a", "armeabi-v7a", "x86_64")
fun missingAlertaCoreAbis(): List<String> =
    alertaCoreAbis.filterNot { alertaCoreJniLibs.resolve("$it/libalerta_uniffi.so").isFile }

val checkAlertaCoreNativeLibs by tasks.registering {
    description = "Exige libalerta_uniffi.so por ABI antes de armar el release."
    val jniLibs = alertaCoreJniLibs
    val abis = alertaCoreAbis
    doLast {
        val missing = abis.filterNot { jniLibs.resolve("$it/libalerta_uniffi.so").isFile }
        if (missing.isNotEmpty()) {
            throw GradleException(
                "Faltan las .so de alerta-core para $missing en $jniLibs. Compilalas con cargo ndk (engine/bindings/android/README.md)."
            )
        }
    }
}

tasks.matching { it.name == "preReleaseBuild" || it.name == "preMinifiedBuild" }.configureEach { dependsOn(checkAlertaCoreNativeLibs) }
tasks.matching { it.name == "preDebugBuild" }.configureEach {
    doFirst {
        val missing = missingAlertaCoreAbis()
        if (missing.isNotEmpty()) logger.warn("Aviso: faltan las .so de alerta-core para $missing; el ruteo sin conexión no funcionará en este APK.")
    }
}

// D37: sin SDK de analítica. Se excluyen en todas las configuraciones (firebase-messaging no los necesita) y
// checkNoAnalyticsDependencies lo verifica, también para el árbol de FCM aunque esta compilación no tenga google-services.json.
val analyticsModules = mapOf(
    "com.google.firebase" to listOf("firebase-analytics", "firebase-analytics-ktx"),
    "com.google.android.gms" to listOf(
        "play-services-measurement", "play-services-measurement-api", "play-services-measurement-base",
        "play-services-measurement-impl", "play-services-measurement-sdk", "play-services-measurement-sdk-api",
    ),
)
configurations.configureEach {
    analyticsModules.forEach { (group, modules) -> modules.forEach { exclude(group = group, module = it) } }
}

// Mismo árbol de FCM que entra con google-services.json, para revisarlo siempre (no se empaqueta).
val pushFcmDependencyCheck: Configuration by configurations.creating {
    isCanBeConsumed = false
    isCanBeResolved = true
}

dependencies {
    implementation(libs.alerta.core.android)

    if (pushFcmEnabled) {
        implementation(platform(libs.firebase.bom))
        implementation(libs.firebase.messaging)
    }
    pushFcmDependencyCheck(platform(libs.firebase.bom))
    pushFcmDependencyCheck(libs.firebase.messaging)

    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.activity.compose)

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.material.icons.extended)
    debugImplementation(libs.androidx.compose.ui.tooling)

    implementation(libs.androidx.navigation.compose)

    implementation(libs.hilt.android)
    ksp(libs.hilt.compiler)
    implementation(libs.androidx.hilt.navigation.compose)
    implementation(libs.androidx.hilt.work)
    ksp(libs.androidx.hilt.compiler)

    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.kotlinx.serialization.json)

    implementation(libs.retrofit.core)
    implementation(libs.retrofit.kotlinx.serialization)
    implementation(libs.okhttp.core)
    implementation(libs.okhttp.logging)

    // Room + WorkManager: cola sin conexión de reportes (PT-23); las cuadrillas (PT-27) la reutilizan.
    implementation(libs.androidx.room.runtime)
    implementation(libs.androidx.room.ktx)
    ksp(libs.androidx.room.compiler)
    implementation(libs.androidx.work.runtime.ktx)

    implementation(libs.maplibre.android.sdk)

    // Reporte (PT-23): foto con CameraX (se achica y recomprime en el teléfono) y ubicación por GPS.
    implementation(libs.androidx.camera.core)
    implementation(libs.androidx.camera.camera2)
    implementation(libs.androidx.camera.lifecycle)
    implementation(libs.androidx.camera.view)
    implementation(libs.androidx.exifinterface)
    implementation(libs.play.services.location)
    implementation(libs.kotlinx.coroutines.play.services)

    implementation(libs.androidx.credentials)
    implementation(libs.androidx.credentials.play.services.auth)
    implementation(libs.googleid)
    implementation(libs.tink.android)

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.okhttp.mockwebserver)
    // JNA de escritorio (con libjnidispatch del host) para usar los bindings de UniFFI en la JVM (V39).
    testImplementation(libs.jna)

    androidTestImplementation(libs.junit)
    androidTestImplementation(libs.androidx.test.ext.junit)
    androidTestImplementation(libs.androidx.test.runner)
    androidTestImplementation(platform(libs.androidx.compose.bom))
    androidTestImplementation(libs.androidx.compose.ui.test.junit4)
    debugImplementation(libs.androidx.compose.ui.test.manifest)
    // ComponentActivity de las pruebas de Compose también en la compilación minificada de prueba (nunca en release).
    "minifiedImplementation"(libs.androidx.compose.ui.test.manifest)
}

// La configuración de revisión pide las mismas variantes que el release (atributos de AGP: Android, runtime, release).
afterEvaluate {
    val release = configurations.getByName("releaseRuntimeClasspath")
    pushFcmDependencyCheck.attributes {
        release.attributes.keySet().forEach { key ->
            @Suppress("UNCHECKED_CAST")
            val typed = key as Attribute<Any>
            release.attributes.getAttribute(typed)?.let { attribute(typed, it) }
        }
    }
}

val checkNoAnalyticsDependencies by tasks.registering {
    description = "D37: falla si un SDK de analítica (firebase-analytics, play-services-measurement) entra en la app o en FCM."
    group = "verification"
    val checked = listOf("debugRuntimeClasspath", "releaseRuntimeClasspath", pushFcmDependencyCheck.name)
    val forbidden = analyticsModules
    doLast {
        val modules = checked.flatMap { name ->
            configurations.getByName(name).incoming.resolutionResult.allComponents.mapNotNull { it.id as? ModuleComponentIdentifier }
        }.distinctBy { "${it.group}:${it.module}" }
        val found = modules.filter { id ->
            forbidden[id.group]?.contains(id.module) == true || id.module.contains("analytics", ignoreCase = true)
        }
        if (found.isNotEmpty()) throw GradleException("SDK de analítica en las dependencias (D37): ${found.joinToString { "${it.group}:${it.module}:${it.version}" }}")
        val fcm = modules.count { it.group == "com.google.firebase" }
        logger.lifecycle("Sin SDK de analítica: ${modules.size} módulos revisados ($fcm de Firebase), FCM ${if (pushFcmEnabled) "activo" else "sin configurar"}.")
    }
}

tasks.matching { it.name == "preReleaseBuild" }.configureEach { dependsOn(checkNoAnalyticsDependencies) }
tasks.matching { it.name == "check" }.configureEach { dependsOn(checkNoAnalyticsDependencies) }
