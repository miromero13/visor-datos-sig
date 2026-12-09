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

android {
    namespace = "com.visordatossig.alerta"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.visordatossig.alerta"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"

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
    }

    buildTypes {
        debug {
            buildConfigField("String", "API_BASE_URL", debugApiBaseUrl.asBuildConfigString())
        }
        release {
            buildConfigField("String", "API_BASE_URL", releaseApiBaseUrl.asBuildConfigString())
            isMinifyEnabled = false
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    sourceSets {
        getByName("androidTest") {
            // V38 en el dispositivo: los mismos casos que .NET, WASM y la JVM, sin copiarlos.
            assets.srcDir(rootProject.file("../engine/fixtures/equivalence"))
            java.srcDir(rootProject.file("../engine/bindings/android/equivalence-shared/kotlin"))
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

tasks.matching { it.name == "preReleaseBuild" }.configureEach { dependsOn(checkAlertaCoreNativeLibs) }
tasks.matching { it.name == "preDebugBuild" }.configureEach {
    doFirst {
        val missing = missingAlertaCoreAbis()
        if (missing.isNotEmpty()) logger.warn("Aviso: faltan las .so de alerta-core para $missing; el ruteo sin conexión no funcionará en este APK.")
    }
}

dependencies {
    implementation(libs.alerta.core.android)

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

    androidTestImplementation(libs.junit)
    androidTestImplementation(libs.androidx.test.ext.junit)
    androidTestImplementation(libs.androidx.test.runner)
    androidTestImplementation(platform(libs.androidx.compose.bom))
    androidTestImplementation(libs.androidx.compose.ui.test.junit4)
    debugImplementation(libs.androidx.compose.ui.test.manifest)
}
