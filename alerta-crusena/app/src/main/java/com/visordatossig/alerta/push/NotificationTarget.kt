package com.visordatossig.alerta.push

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.util.UUID

/**
 * Destino de un aviso tocado. Los datos del mensaje (backend/docs/notificaciones.md) son `tipo` e `idIncidente`, sin
 * coordenadas: la app ubica el incidente por su id. Otros tipos (por ejemplo `OrdenAsignada`) solo abren la app.
 */
sealed interface NotificationTarget {
    val idIncidente: String

    /** Incidente confirmado cerca de un lugar guardado: se abre en el mapa ciudadano. */
    data class IncidenteCerca(override val idIncidente: String) : NotificationTarget

    /** Reporte nuevo para revisar: se abre en la bandeja del modo Validador. */
    data class ReportePendiente(override val idIncidente: String) : NotificationTarget

    /** Cambió el estado de un reporte propio (T29, también trae `estado`): se abre «Mis reportes» en ese reporte. */
    data class CambioEstadoReporte(override val idIncidente: String) : NotificationTarget

    companion object {
        const val EXTRA_TIPO = "tipo"
        const val EXTRA_ID_INCIDENTE = "idIncidente"

        /** Null con un tipo desconocido o un id que no es un GUID (nunca se arma una URL con lo que no lo sea). */
        fun from(tipo: String?, idIncidente: String?): NotificationTarget? {
            val id = idIncidente?.trim()?.takeIf(::isGuid) ?: return null
            return when (tipo?.trim()) {
                "IncidenteCerca" -> IncidenteCerca(id)
                "ReportePendiente" -> ReportePendiente(id)
                "CambioEstadoReporte" -> CambioEstadoReporte(id)
                else -> null
            }
        }

        private fun isGuid(value: String): Boolean =
            value.length == 36 && runCatching { UUID.fromString(value) }.isSuccess
    }
}

/** Aviso tocado pendiente de abrir; lo consume la pantalla que lo muestra (una sola vez). */
class NotificationRouter {
    private val state = MutableStateFlow<NotificationTarget?>(null)
    val target: StateFlow<NotificationTarget?> = state.asStateFlow()

    fun open(target: NotificationTarget) {
        state.value = target
    }

    /** Solo borra si [target] sigue siendo el pendiente (un aviso nuevo no se pierde). */
    fun consume(target: NotificationTarget) {
        state.compareAndSet(target, null)
    }
}
