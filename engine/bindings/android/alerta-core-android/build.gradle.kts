// Biblioteca Android (AAR): bindings Kotlin generados por UniFFI en src/main/kotlin y
// libalerta_uniffi.so por ABI en src/main/jniLibs (cargo ndk -o …, ver README).
plugins {
    alias(libs.plugins.android.library)
    alias(libs.plugins.kotlin.android)
}

android {
    namespace = "com.visordatossig.alerta.core"
    compileSdk = 35

    defaultConfig {
        minSdk = 26
        consumerProguardFiles("consumer-rules.pro")
        ndk {
            abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    // UniFFI usa JNA; en Android va el AAR (trae libjnidispatch.so por ABI).
    implementation("${libs.jna.get()}@aar")
}
