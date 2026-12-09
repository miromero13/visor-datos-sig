package com.visordatossig.alerta.places

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.network.LugarPatchRequest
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
 * Las ediciones (nombre y `recibirAvisos`) usan `PATCH /api/lugares/{id}` conservando el mismo id y punto.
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

    /** Cambia `recibirAvisos` en el lugar existente con `PATCH /api/lugares/{id}`. */
    suspend fun setRecibirAvisos(lugar: LugarGuardado, enabled: Boolean): ApiResult<LugarGuardado> {
        if (lugar.recibirAvisos == enabled) return ApiResult.Ok(lugar)
        return apiCall { api.actualizar(lugar.id, LugarPatchRequest(recibirAvisos = enabled)) }
    }

    /** Cambia el nombre del lugar existente con `PATCH /api/lugares/{id}`. */
    suspend fun rename(lugar: LugarGuardado, nombre: String): ApiResult<LugarGuardado> {
        val name = nombre.trim()
        if (name.isEmpty() || name.length > PlacesMessages.MAX_NOMBRE) return ApiResult.Problem(400, PlacesMessages.NOMBRE_INVALIDO)
        if (name == lugar.nombre) return ApiResult.Ok(lugar)
        return apiCall { api.actualizar(lugar.id, LugarPatchRequest(nombre = name)) }
    }
}
