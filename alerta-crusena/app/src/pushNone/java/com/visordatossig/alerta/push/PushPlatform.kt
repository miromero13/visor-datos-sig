package com.visordatossig.alerta.push

import android.content.Context

/**
 * Compilación sin `app/google-services.json`: no hay Firebase ni avisos push. La app funciona igual y Ajustes muestra
 * «Avisos push no configurados» (ver README, «Avisos push»). La versión con FCM está en `src/pushFcm`.
 */
object PushPlatform {
    @Suppress("UNUSED_PARAMETER")
    fun tokenSource(context: Context): PushTokenSource = NoPushTokenSource
}
