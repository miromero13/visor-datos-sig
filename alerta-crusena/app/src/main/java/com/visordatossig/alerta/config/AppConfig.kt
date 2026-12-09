package com.visordatossig.alerta.config

import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.map.MapDefaults

/**
 * Configuración por tipo de compilación (ver alerta-crusena/app/build.gradle.kts): API en release fija en
 * https://api-alerta.devhooh.com/, en debug desde `alerta.apiBaseUrl.debug`; el ID de cliente web de Google
 * desde `alerta.googleWebClientId` (vacío = inicio con Google no configurado).
 */
data class AppConfig(
    val apiBaseUrl: String,
    val googleWebClientId: String?,
    val mapStyleUrl: String,
    /** Servidor de mapas (Photon y OSRM desde el teléfono, plan §5.2); se usa tal cual (D11). */
    val mapServerUrl: String = MapDefaults.MAP_SERVER_URL,
) {
    val googleSignInConfigured: Boolean get() = !googleWebClientId.isNullOrBlank()

    companion object {
        fun fromBuildConfig(): AppConfig = AppConfig(
            apiBaseUrl = BuildConfig.API_BASE_URL,
            googleWebClientId = BuildConfig.GOOGLE_WEB_CLIENT_ID.takeIf { it.isNotBlank() },
            mapStyleUrl = BuildConfig.MAP_STYLE_URL,
            mapServerUrl = BuildConfig.MAP_SERVER_URL,
        )
    }
}
