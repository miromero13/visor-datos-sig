package com.visordatossig.alerta.push

import android.os.Build
import com.visordatossig.alerta.session.KeyValueStorage

object NotificationPermissionTexts {
    const val TITLE = "¿Te avisamos en este teléfono?"
    const val BODY =
        "Activá los avisos para enterarte cuando te asignen una orden de cuadrilla, cuando cambie el estado de tus " +
            "reportes o cuando se confirme un incidente cerca de tus lugares guardados. Podés cambiarlo cuando quieras " +
            "desde «Avisos en este teléfono»."
    const val ALLOW = "Activar avisos"
    const val LATER = "Ahora no"
}

/**
 * Android 13+ (S28): después de entrar con sesión se explica para qué sirven los avisos y recién con «Activar avisos» se
 * pide `POST_NOTIFICATIONS`. Se pregunta una sola vez por instalación (contestada o descartada); después se activa desde
 * «Avisos en este teléfono». Sin Firebase en la compilación no se pregunta.
 */
class NotificationPermissionPrompt(private val storage: KeyValueStorage) {

    fun shouldAsk(configured: Boolean, sdkInt: Int, granted: Boolean): Boolean =
        configured && sdkInt >= Build.VERSION_CODES.TIRAMISU && !granted && storage.get(KEY) == null

    fun markAsked() = storage.put(KEY, "1")

    companion object {
        const val KEY = "permiso_avisos_pedido"
    }
}
