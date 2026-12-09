package com.visordatossig.alerta.push

import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage

/**
 * Mensajes de FCM. Con la app en segundo plano, el sistema muestra el aviso en el canal por defecto
 * (`default_notification_channel_id`) y al tocarlo abre MainActivity con `tipo` e `idIncidente` en los extras. Con la
 * app abierta llega acá y se muestra con el mismo canal y el mismo destino.
 */
class AlertaMessagingService : FirebaseMessagingService() {

    /** Token nuevo: se vuelve a registrar en la API (si no hay sesión, el trabajo termina sin hacer nada). */
    override fun onNewToken(token: String) {
        WorkManagerPushScheduler(applicationContext).schedule()
    }

    override fun onMessageReceived(message: RemoteMessage) {
        val notification = message.notification ?: return
        AlertaNotifications.show(applicationContext, notification.title, notification.body, message.data)
    }
}
