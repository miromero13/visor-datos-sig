// Alerta Cruceña (Etapa 6): proyecto Gradle propio, separado de mobile/ (GeoIT Operaciones no cambia).
pluginManagement {
    repositories {
        google {
            content {
                includeGroupByRegex("com\\.android.*")
                includeGroupByRegex("com\\.google.*")
                includeGroupByRegex("androidx.*")
            }
        }
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "AlertaCrucena"
include(":app")

// alerta-core (D43) desde el código fuente: build compuesto con engine/bindings/android, sin copiar
// los bindings ni publicar un AAR. Las .so de cargo ndk tienen que estar en su jniLibs (README).
includeBuild("../engine/bindings/android") {
    dependencySubstitution {
        substitute(module("com.visordatossig.alerta:alerta-core-android")).using(project(":alerta-core-android"))
    }
}
