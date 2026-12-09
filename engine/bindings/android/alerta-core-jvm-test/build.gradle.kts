// Prueba de equivalencia V38 en la JVM del host: compila los mismos bindings Kotlin
// del AAR contra JNA de escritorio y carga libalerta_uniffi.{dylib,so} compilada para
// el host (por defecto engine/target/release; -PalertaNativeDir=… para otra carpeta).
plugins {
    alias(libs.plugins.kotlin.jvm)
}

kotlin {
    jvmToolchain(17)
    sourceSets["main"].kotlin.srcDir("../alerta-core-android/src/main/kotlin")
    // Ejecución de consultas V38 compartida con la prueba en el dispositivo (alerta-crusena/app, androidTest).
    sourceSets["test"].kotlin.srcDir("../equivalence-shared/kotlin")
}

dependencies {
    implementation(libs.jna)
    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.serialization.json)
}

val engineDir = rootDir.resolve("../..").canonicalFile
val nativeDir = (findProperty("alertaNativeDir") as String?)?.let { file(it) }
    ?: engineDir.resolve("target/release")

tasks.test {
    systemProperty("jna.library.path", nativeDir.absolutePath)
    systemProperty("alerta.fixtures.dir",
        System.getenv("ALERTA_FIXTURES_DIR") ?: engineDir.resolve("fixtures/equivalence").absolutePath)
    inputs.dir(engineDir.resolve("fixtures/equivalence"))
    testLogging {
        events("passed", "failed")
        exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL
    }
}
