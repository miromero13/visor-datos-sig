package com.visordatossig.alerta.places

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.network.LugarRequest
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.LugaresData
import com.visordatossig.alerta.network.apiCall
import com.visordatossig.alerta.network.apiCallNoContent
import com.visordatossig.alerta.route.LatLon

object PlacesMessages {
    const val MAX_NOMBRE = 100
    /** El mismo texto que la API (400), para no pedirle lo que va a rechazar. */
    const val NOMBRE_INVALIDO = "Poné un nombre para el lugar (hasta 100 caracteres)."
    const val SIN_UBICACION = "Elegí el lugar en el mapa o usá tu ubicación."
    const val SIN_GPS = "No pudimos obtener tu ubicación. Activá la ubicación del teléfono o elegí el lugar en el mapa."
    const val NECESITA_PERMISO = "Para usar tu ubicación, dale permiso de ubicación a la app. También podés elegir el lugar en el mapa."
}

/**
 * Lugares guardados (PT-24) en `/api/lugares`. El límite por cuenta lo decide el servidor: su 409 se muestra tal cual.
 *
 * La API no tiene un endpoint para cambiar `recibirAvisos` de un lugar existente: [setRecibirAvisos] guarda una copia
 * con el valor nuevo y borra el original (ver README, «Lugares guardados»).
 */
class PlacesRepository(private val api: LugaresApi) {

    suspend fun list(): ApiResult<LugaresData> = apiCall { api.listar() }

    suspend fun add(nombre: String, point: LatLon?, recibirAvisos: Boolean): ApiResult<LugarGuardado> {
        val name = nombre.trim()
        if (name.isEmpty() || name.length > PlacesMessages.MAX_NOMBRE) return ApiResult.Problem(400, PlacesMessages.NOMBRE_INVALIDO)
        if (point == null || !point.lat.isFinite() || !point.lon.isFinite()) return ApiResult.Problem(400, PlacesMessages.SIN_UBICACION)
        return apiCall { api.agregar(LugarRequest(name, point.lat, point.lon, recibirAvisos)) }
    }

    suspend fun delete(id: String): ApiResult<Unit> = apiCallNoContent { api.eliminar(id) }

    /**
     * Cambia los avisos de [lugar]: primero guarda la copia (así nunca se pierde el lugar) y después borra el original.
     * Si la cuenta está en el máximo, borra primero y vuelve a guardar; si ese segundo alta falla, restaura el original.
     */
    suspend fun setRecibirAvisos(lugar: LugarGuardado, enabled: Boolean): ApiResult<LugarGuardado> {
        if (lugar.recibirAvisos == enabled) return ApiResult.Ok(lugar)
        val point = LatLon(lugar.lat, lugar.lon)
        return when (val copy = add(lugar.nombre, point, enabled)) {
            is ApiResult.Ok -> when (val deleted = delete(lugar.id)) {
                is ApiResult.Ok -> copy
                is ApiResult.Problem -> if (deleted.status == 404) copy else undo(copy.data, deleted)
                is ApiResult.Network -> undo(copy.data, deleted)
            }
            is ApiResult.Problem -> if (copy.status != 409) copy else replaceAtLimit(lugar, point, enabled)
            is ApiResult.Network -> copy
        }
    }

    private suspend fun replaceAtLimit(lugar: LugarGuardado, point: LatLon, enabled: Boolean): ApiResult<LugarGuardado> {
        when (val deleted = delete(lugar.id)) {
            is ApiResult.Ok -> Unit
            is ApiResult.Problem -> return deleted
            is ApiResult.Network -> return deleted
        }
        val saved = add(lugar.nombre, point, enabled)
        if (saved !is ApiResult.Ok) add(lugar.nombre, point, lugar.recibirAvisos)
        return saved
    }

    /** El original no se pudo borrar: se quita la copia para no duplicar el lugar. */
    private suspend fun undo(copy: LugarGuardado, failure: ApiResult<Unit>): ApiResult<LugarGuardado> {
        delete(copy.id)
        return when (failure) {
            is ApiResult.Problem -> failure
            is ApiResult.Network -> failure
            is ApiResult.Ok -> ApiResult.Ok(copy)
        }
    }
}
