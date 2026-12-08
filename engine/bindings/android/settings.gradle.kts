// Enlace Android de alerta-core (PT-58): biblioteca AAR con los bindings de UniFFI y
// las .so de cargo-ndk, más una prueba en la JVM del host (JNA) para la equivalencia V38.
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

rootProject.name = "alerta-core-bindings"
include(":alerta-core-android")
include(":alerta-core-jvm-test")
