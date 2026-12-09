package com.visordatossig.alerta.map

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.places.PlacesRepository

sealed interface LocateResult {
    data class Found(val incident: PublicIncident) : LocateResult
    data class NotFound(val message: String) : LocateResult
}

/**
 * Ubica el incidente de un aviso «cerca de tu lugar guardado» (el mensaje no trae coordenadas): lo busca en el mapa
 * público alrededor de cada lugar con avisos, de a uno, hasta encontrarlo.
 */
class IncidentLocator(private val places: PlacesRepository, private val incidents: PublicIncidentsRepository) {

    suspend fun locate(id: String): LocateResult {
        val saved = when (val r = places.list()) {
            is ApiResult.Ok -> r.data.items
            is ApiResult.Problem -> return LocateResult.NotFound(r.message)
            is ApiResult.Network -> return LocateResult.NotFound(r.message)
        }
        val withNotices = saved.filter { it.recibirAvisos }.ifEmpty { saved }
        var lastError: String? = null
        for (place in withNotices) {
            val box = BBox(place.lon - PADDING_DEG, place.lat - PADDING_DEG, place.lon + PADDING_DEG, place.lat + PADDING_DEG)
            when (val r = incidents.load(box)) {
                is ApiResult.Ok -> r.data.firstOrNull { it.id.equals(id, ignoreCase = true) }?.let { return LocateResult.Found(it) }
                is ApiResult.Problem -> lastError = r.message
                is ApiResult.Network -> lastError = r.message
            }
        }
        return LocateResult.NotFound(lastError ?: NOT_FOUND)
    }

    companion object {
        /** ~2,2 km: cubre hasta 5 anillos H3 de resolución 9 (`Notificaciones__AnillosH3` va de 0 a 5). */
        const val PADDING_DEG = 0.02
        const val NOT_FOUND = "Ese incidente ya no está en el mapa: puede que se haya resuelto o vencido."
    }
}
