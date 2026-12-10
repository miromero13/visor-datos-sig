package com.visordatossig.alerta.config

import android.content.Context
import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.map.MapDefaults

/**
 * Configuración por tipo de compilación (ver alerta-crusena/app/build.gradle.kts): API en release fija en
 * https://api-alerta.devhooh.com/, en debug desde `alerta.apiBaseUrl.debug`; el ID de cliente web de Google
 * desde `alerta.googleWebClientId` o, si viene vacío, desde `default_web_client_id` generado por `google-services.json`.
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
        /** Panel web del equipo (D22): administración de roles, entidades y auditoría; también «Eliminar mi cuenta». */
        const val PANEL_URL = "https://alerta.devhooh.com/panel"

        /** Aviso de privacidad publicado (Etapa 11, P2). */
        const val PRIVACY_URL = "https://alerta.devhooh.com/privacidad"

        fun fromBuildConfig(): AppConfig = AppConfig(
            apiBaseUrl = BuildConfig.API_BASE_URL,
            googleWebClientId = BuildConfig.GOOGLE_WEB_CLIENT_ID.takeIf { it.isNotBlank() },
            mapStyleUrl = BuildConfig.MAP_STYLE_URL,
            mapServerUrl = BuildConfig.MAP_SERVER_URL,
        )

        /**
         * Usa `BuildConfig.GOOGLE_WEB_CLIENT_ID` si se configuró en Gradle; si viene vacío, toma
         * `R.string.default_web_client_id` generado por el plugin `google-services` desde `app/google-services.json`.
         */
        fun fromContext(context: Context): AppConfig {
            val base = fromBuildConfig()
            if (base.googleSignInConfigured) return base
            val id = context.resources.getIdentifier("default_web_client_id", "string", context.packageName)
            val fromFirebase = if (id != 0) context.getString(id).trim().takeIf { it.isNotEmpty() } else null
            return if (fromFirebase != null) base.copy(googleWebClientId = fromFirebase) else base
        }
    }
}
