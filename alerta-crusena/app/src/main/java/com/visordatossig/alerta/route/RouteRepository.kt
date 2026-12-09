package com.visordatossig.alerta.route

import com.visordatossig.alerta.map.MapDefaults
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.PhotonFeature
import com.visordatossig.alerta.network.PuntoLatLon
import com.visordatossig.alerta.network.RutaRequest
import com.visordatossig.alerta.network.apiCall
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import java.io.IOException
import java.util.Locale

/** Un resultado de Photon. */
data class Place(val id: String, val label: String, val lat: Double, val lon: Double)

sealed interface SearchResult {
    data class Ok(val places: List<Place>) : SearchResult
    data class Error(val message: String) : SearchResult
}

/** Resultado de una ruta segura (plan §5.2). [osmSnapshot]: fecha de la instantánea OSM del grafo de la API. */
sealed interface RouteOutcome {
    val osmSnapshot: String?
    /** True cuando OSRM no respondió y la ruta salió solo de la API (paso 4). */
    val osrmUnavailable: Boolean

    data class Found(
        val geometry: List<LatLon>,
        val motor: String,
        val distanceM: Double?,
        val durationS: Double?,
        override val osmSnapshot: String?,
        override val osrmUnavailable: Boolean,
    ) : RouteOutcome

    /** `SinRuta`: todos los caminos pasan por un bloqueo. Nunca se dibujan líneas rectas. */
    data class NoRoute(override val osmSnapshot: String?, override val osrmUnavailable: Boolean) : RouteOutcome

    /** `FueraDeRed`: el origen o el destino quedan lejos de la red vial. */
    data class OutsideNetwork(val point: String?, val nearestCm: Long?, override val osmSnapshot: String?, override val osrmUnavailable: Boolean) : RouteOutcome

    data class Error(val message: String, override val osmSnapshot: String? = null, override val osrmUnavailable: Boolean = false) : RouteOutcome
}

object RouteMessages {
    const val SEARCH_FAILED = "No se pudo buscar la dirección. Probá de nuevo en unos segundos."
    const val SEARCH_TOO_MANY = "Demasiadas búsquedas seguidas. Esperá un momento y probá de nuevo."
    const val NO_ROUTE = "No hay ruta segura ahora. Probá más tarde."
    const val OSRM_DOWN = "El servidor de rutas no respondió: la calculó Alerta Cruceña con su propia red vial."

    fun outsideNetwork(point: String?): String = when (point) {
        "origen" -> "Tu ubicación queda lejos de las calles de la red vial. Acercate a una calle y volvé a intentar."
        "destino" -> "El destino queda lejos de las calles de la red vial. Elegí un punto sobre una calle."
        else -> "El origen o el destino quedan lejos de las calles de la red vial."
    }
}

/**
 * Ruta segura (PT-24): destino con Photon; ruta con OSRM desde el teléfono y verificación con `POST /api/rutas`
 * (canal App). Si OSRM falla (sin red hacia el servidor de mapas, 429, 502, sin ruta) la API calcula sola con su grafo.
 */
class RouteRepository(
    private val mapServer: MapServerApi,
    private val api: IncidentesApi,
) {
    suspend fun search(query: String, limit: Int = 6): SearchResult {
        val q = query.trim()
        if (q.isEmpty()) return SearchResult.Ok(emptyList())
        val response = try {
            mapServer.buscar(q, MapDefaults.START_LATITUDE, MapDefaults.START_LONGITUDE, limit)
        } catch (_: IOException) {
            return SearchResult.Error(RouteMessages.SEARCH_FAILED)
        } catch (_: SerializationException) {
            return SearchResult.Error(RouteMessages.SEARCH_FAILED)
        }
        if (response.code() == 429) return SearchResult.Error(RouteMessages.SEARCH_TOO_MANY)
        val body = response.body()
        if (!response.isSuccessful || body == null) return SearchResult.Error(RouteMessages.SEARCH_FAILED)
        return SearchResult.Ok(body.features.mapIndexedNotNull(::toPlace))
    }

    suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome {
        val osrm = osrmRoute(origin, destination)
        val request = RutaRequest(
            origen = PuntoLatLon(origin.lat, origin.lon),
            destino = PuntoLatLon(destination.lat, destination.lon),
            osrm = osrm?.geometry,
            osrmPrecision = if (osrm != null) 6 else null,
            canal = "App",
        )
        val unavailable = osrm == null
        return when (val result = apiCall { api.ruta(request) }) {
            is ApiResult.Problem -> RouteOutcome.Error(result.message, osrmUnavailable = unavailable)
            is ApiResult.Network -> RouteOutcome.Error(result.message, osrmUnavailable = unavailable)
            is ApiResult.Ok -> {
                val data = result.data
                when (data.resultado) {
                    "Ruta" -> when {
                        data.motor == "osrm" && osrm != null ->
                            RouteOutcome.Found(osrm.points, "osrm", osrm.distance, osrm.duration, data.fechaInstantaneaOsm, false)
                        data.ruta != null -> RouteOutcome.Found(
                            data.ruta.geometria.coordinates.mapNotNull { c -> if (c.size >= 2) LatLon(c[1], c[0]) else null },
                            data.motor,
                            data.ruta.distanciaM,
                            data.ruta.duracionS,
                            data.fechaInstantaneaOsm,
                            unavailable,
                        )
                        else -> RouteOutcome.Error(RouteMessages.NO_ROUTE, data.fechaInstantaneaOsm, unavailable)
                    }
                    "SinRuta" -> RouteOutcome.NoRoute(data.fechaInstantaneaOsm, unavailable)
                    "FueraDeRed" -> RouteOutcome.OutsideNetwork(data.punto, data.nearestCm, data.fechaInstantaneaOsm, unavailable)
                    else -> RouteOutcome.Error(RouteMessages.NO_ROUTE, data.fechaInstantaneaOsm, unavailable)
                }
            }
        }
    }

    private data class OsrmGeometry(val geometry: String, val points: List<LatLon>, val distance: Double?, val duration: Double?)

    /** Null si OSRM no respondió con una ruta usable (paso 4 del plan §5.2: se pide solo a la API). */
    private suspend fun osrmRoute(origin: LatLon, destination: LatLon): OsrmGeometry? {
        val coordinates = String.format(Locale.ROOT, "%.6f,%.6f;%.6f,%.6f", origin.lon, origin.lat, destination.lon, destination.lat)
        val response = try {
            mapServer.ruta(coordinates)
        } catch (_: IOException) {
            return null
        } catch (_: SerializationException) {
            return null
        }
        val body = response.body() ?: return null
        if (!response.isSuccessful || body.code != "Ok") return null
        val first = body.routes.firstOrNull() ?: return null
        val geometry = first.geometry?.takeIf { it.isNotEmpty() } ?: return null
        val points = runCatching { Polyline.decode(geometry, 6) }.getOrNull()?.takeIf { it.size >= 2 } ?: return null
        return OsrmGeometry(geometry, points, first.distance, first.duration)
    }

    private fun toPlace(index: Int, feature: PhotonFeature): Place? {
        val coordinates = feature.geometry?.coordinates ?: return null
        if (coordinates.size < 2) return null
        val (lon, lat) = coordinates[0] to coordinates[1]
        if (!lat.isFinite() || !lon.isFinite() || kotlin.math.abs(lat) > 90 || kotlin.math.abs(lon) > 180) return null
        fun text(key: String): String = (feature.properties[key] as? JsonPrimitive)?.contentOrNull?.trim().orEmpty()
        val street = listOf(text("street"), text("housenumber")).filter { it.isNotEmpty() }.joinToString(" ")
        val parts = listOf(text("name").ifEmpty { street }, text("district"), text("city").ifEmpty { text("county").ifEmpty { text("state") } })
        val label = parts.filter { it.isNotEmpty() }.distinct().joinToString(", ")
        if (label.isEmpty()) return null
        val osmId = text("osm_type") + text("osm_id")
        return Place(osmId.ifEmpty { "$index-$lat,$lon" }, label, lat, lon)
    }
}
