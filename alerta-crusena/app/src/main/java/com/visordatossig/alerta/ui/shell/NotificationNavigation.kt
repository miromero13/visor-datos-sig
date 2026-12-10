package com.visordatossig.alerta.ui.shell

import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.roles.Mode

/**
 * Modo que abre un aviso tocado (PT-28, PT-47; T29: el cambio de estado de un reporte propio abre «Mis reportes»; S28:
 * una orden asignada abre la sección de cuadrilla y una alerta de zona, el mapa).
 */
fun NotificationTarget.mode(): Mode = when (this) {
    is NotificationTarget.IncidenteCerca -> Mode.Ciudadano
    is NotificationTarget.ReportePendiente -> Mode.Validador
    is NotificationTarget.CambioEstadoReporte -> Mode.Ciudadano
    is NotificationTarget.OrdenAsignada -> Mode.Cuadrilla
    is NotificationTarget.AlertaLluvia -> Mode.Ciudadano
}

/** Qué hace la carcasa con un aviso tocado: a qué modo ir (null: quedarse) y si lo descarta ella misma. */
data class NotificationNavigation(val navigateTo: Mode?, val consume: Boolean)

/**
 * Si la cuenta no tiene el modo, el aviso se descarta. Los que una pantalla consume (mapa con el incidente, «Mis
 * reportes», bandeja del Validador) quedan pendientes para ella; los que solo abren una sección (orden asignada: la
 * lista de órdenes de la cuadrilla; alerta de lluvia: el mapa) los descarta la carcasa al navegar.
 */
fun notificationNavigation(target: NotificationTarget, modes: List<Mode>, current: Mode): NotificationNavigation {
    val mode = target.mode()
    if (mode !in modes) return NotificationNavigation(navigateTo = null, consume = true)
    val consumedByShell = target is NotificationTarget.OrdenAsignada || target is NotificationTarget.AlertaLluvia
    return NotificationNavigation(navigateTo = mode.takeIf { it != current }, consume = consumedByShell)
}
