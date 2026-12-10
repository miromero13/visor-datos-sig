package com.visordatossig.alerta.push

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.util.UUID

/**
 * Destino de un aviso tocado. Los datos del mensaje (backend/docs/notificaciones.md) traen `tipo` y, según el tipo,
 * `idIncidente`, `idOrden` o `idAlerta`, sin coordenadas: la app ubica cada cosa por su id.
 */
sealed interface NotificationTarget {
    /** Null solo en avisos que no son de un incidente (alerta de lluvia). */
    val idIncidente: String?

    /** Incidente confirmado cerca de un lugar guardado: se abre en el mapa ciudadano. */
    data class IncidenteCerca(override val idIncidente: String) : NotificationTarget

    /** Reporte nuevo para revisar: se abre en la bandeja del modo Validador. */
    data class ReportePendiente(override val idIncidente: String) : NotificationTarget

    /** Cambió el estado de un reporte propio (T29, también trae `estado`): se abre «Mis reportes» en ese reporte. */
    data class CambioEstadoReporte(override val idIncidente: String) : NotificationTarget

    /** Orden asignada a la cuadrilla (también trae `prioridad`): se abre la sección de cuadrilla, con sus órdenes. */
    data class OrdenAsignada(val idOrden: String, override val idIncidente: String) : NotificationTarget

    /** Alerta de lluvia sobre la zona de un lugar guardado (`nivel`, `categoria`): se abre el mapa ciudadano. */
    data class AlertaLluvia(val idAlerta: String) : NotificationTarget {
        override val idIncidente: String? get() = null
    }

    companion object {
        const val EXTRA_TIPO = "tipo"
        const val EXTRA_ID_INCIDENTE = "idIncidente"
        const val EXTRA_ID_ORDEN = "idOrden"
        const val EXTRA_ID_ALERTA = "idAlerta"

        /** Los únicos datos del mensaje que viajan al intent del aviso (y que MainActivity lee y quita). */
        val ROUTING_EXTRAS = listOf(EXTRA_TIPO, EXTRA_ID_INCIDENTE, EXTRA_ID_ORDEN, EXTRA_ID_ALERTA)

        fun routingExtras(data: Map<String, String>): Map<String, String> =
            ROUTING_EXTRAS.mapNotNull { key -> data[key]?.let { key to it } }.toMap()

        /** Null con un tipo desconocido o un id que no es un GUID (nunca se arma una URL con lo que no lo sea). */
        fun from(tipo: String?, idIncidente: String?): NotificationTarget? =
            from(mapOf(EXTRA_TIPO to tipo, EXTRA_ID_INCIDENTE to idIncidente))

        /** Desde los datos del mensaje (o los extras del intent). Ids inválidos o faltantes: null. */
        fun from(data: Map<String, String?>): NotificationTarget? {
            val id = data[EXTRA_ID_INCIDENTE]?.trim()?.takeIf(::isGuid)
            return when (data[EXTRA_TIPO]?.trim()) {
                "IncidenteCerca" -> id?.let(::IncidenteCerca)
                "ReportePendiente" -> id?.let(::ReportePendiente)
                "CambioEstadoReporte" -> id?.let(::CambioEstadoReporte)
                "OrdenAsignada" -> {
                    val orden = data[EXTRA_ID_ORDEN]?.trim()?.takeIf(::isGuid)
                    if (orden != null && id != null) OrdenAsignada(orden, id) else null
                }
                "AlertaLluvia" -> data[EXTRA_ID_ALERTA]?.trim()?.takeIf(::isPositiveNumber)?.let(::AlertaLluvia)
                else -> null
            }
        }

        private fun isGuid(value: String): Boolean =
            value.length == 36 && runCatching { UUID.fromString(value) }.isSuccess

        private fun isPositiveNumber(value: String): Boolean =
            value.length in 1..10 && value.all { it in '0'..'9' } && (value.toLongOrNull() ?: 0L) > 0L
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
