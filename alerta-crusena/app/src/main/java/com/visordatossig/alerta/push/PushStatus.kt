package com.visordatossig.alerta.push

/** Lo que muestra «Avisos en este teléfono». [canChange]: se pueden tocar los ajustes de avisos. */
data class PushStatus(val title: String, val detail: String, val canChange: Boolean)

/**
 * [configured]: la compilación tiene Firebase (app/google-services.json). [notificationsAllowed]: el permiso de
 * Android 13+ está dado y las notificaciones de la app no están apagadas. [device]: el registro que confirmó la API.
 */
fun pushStatus(configured: Boolean, notificationsAllowed: Boolean, device: PushDeviceStore.Device?): PushStatus = when {
    !configured -> PushStatus(PushMessages.NOT_CONFIGURED, PushMessages.NOT_CONFIGURED_DETAIL, canChange = false)
    !notificationsAllowed -> PushStatus(PushMessages.BLOCKED, PushMessages.BLOCKED_DETAIL, canChange = true)
    device == null -> PushStatus(PushMessages.REGISTERING, PushMessages.REGISTERING_DETAIL, canChange = true)
    else -> PushStatus(PushMessages.ACTIVE, PushMessages.ACTIVE_DETAIL, canChange = true)
}
