package com.visordatossig.alerta.route

import com.visordatossig.alerta.map.MapDefaults
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.PhotonFeature
import com.visordatossig.alerta.network.PuntoLatLon
import com.visordatossig.alerta.network.RutaData
import com.visordatossig.alerta.network.RutaGrafo
import com.visordatossig.alerta.network.RutaRequest
import com.visordatossig.alerta.network.apiCall
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import com.visordatossig.alerta.nav.GeometryManeuvers
import com.visordatossig.alerta.nav.Maneuver
import com.visordatossig.alerta.nav.ManeuverSource
import com.visordatossig.alerta.nav.OsrmManeuvers
import com.visordatossig.alerta.nav.RouteLine
import com.visordatossig.alerta.nav.ViaPoints
import com.visordatossig.alerta.network.OsrmRuta
import java.io.IOException
import java.util.Locale

/** Un resultado de Photon. */
data class Place(val id: String, val label: String, val lat: Double, val lon: Double)

sealed interface SearchResult {
    data class Ok(val places: List<Place>) : SearchResult
    data class Error(val message: String) : SearchResult
}

/** Un tramo recorrido, con el sentido de la arista (`tramos` de `POST /api/rutas`). */
data class RouteSegment(val idTramo: Long, val desdeNodo: Long, val hastaNodo: Long)

/**
 * Ruta calculada en el teléfono con la copia sin conexión (D43, PT-62), no por la API. [restrictionsAt]: hora de la copia
 * de restricciones (`generadoEn` de la API, ISO 8601), que la tarjeta muestra como «Restricciones al …».
 */
data class OfflineCalculation(val restrictionsAt: String)

/** Resultado de una ruta segura (plan §5.2). [osmSnapshot]: fecha de la instantánea OSM del grafo de la API. */
sealed interface RouteOutcome {
    val osmSnapshot: String?
    /** True cuando OSRM no respondió y la ruta salió solo de la API (paso 4). */
    val osrmUnavailable: Boolean
    /** No null cuando la calculó el teléfono con la copia sin conexión (toda cuenta con sesión, S32). */
    val offline: OfflineCalculation? get() = null

    data class Found(
        val geometry: List<LatLon>,
        val motor: String,
        val distanceM: Double?,
        val durationS: Double?,
        override val osmSnapshot: String?,
        override val osrmUnavailable: Boolean,
        /** Tramos recorridos (solo rutas del grafo; vacío con OSRM). */
        val tramos: List<RouteSegment> = emptyList(),
        override val offline: OfflineCalculation? = null,
        /** Maniobras para la navegación (solo si se pidieron con `steps`); vacío si no se pidieron. */
        val maneuvers: List<Maneuver> = emptyList(),
        /** De dónde salen [maneuvers]: OSRM, OSRM por puntos de paso sobre la geometría de la API o la geometría sola. */
        val maneuverSource: ManeuverSource? = null,
        /** True cuando origen o destino está fuera de la red monitoreada (o la API no respondió) y la ruta no tiene datos de cortes. */
        val withoutIncidentCoverage: Boolean = false,
        /** True cuando el tramo dentro de Santa Cruz se calculó con Rust `alerta-core` y solo el tramo exterior usó OSRM. */
        val partialCoverage: Boolean = false,
        /** Aviso en voseo explicando por qué la ruta no incluye cortes ni bloqueos. */
        val coverageWarning: String? = null,
        /**
         * S32: la ruta pasó la garantía (la calculó el motor con las restricciones, en la API o en el teléfono, o es una línea
         * de OSRM revisada contra los bloqueos). False solo en la línea cruda de OSRM ([Error.uncheckedOsrm]), que nunca se
         * muestra ni se adopta.
         */
        val verified: Boolean = true,
    ) : RouteOutcome

    /** `SinRuta`: todos los caminos pasan por un bloqueo. Nunca se dibujan líneas rectas. */
    data class NoRoute(
        override val osmSnapshot: String?,
        override val osrmUnavailable: Boolean,
        override val offline: OfflineCalculation? = null,
    ) : RouteOutcome

    /** `FueraDeRed`: el origen o el destino quedan lejos de la red vial. */
    data class OutsideNetwork(
        val point: String?,
        val nearestCm: Long?,
        override val osmSnapshot: String?,
        override val osrmUnavailable: Boolean,
        override val offline: OfflineCalculation? = null,
    ) : RouteOutcome

    /**
     * [unreachable]: la API no respondió (sin red, 502, 503 o 504): se calcula en el teléfono con la copia sin conexión.
     * [noSafeRoute] (S32): no se pudo garantizar una ruta que evite las calles bloqueadas (409 `SinRutaSegura` de la API,
     * o sin copia / sin ruta segura en el teléfono); no se muestra ninguna ruta, con [RouteMessages.NO_SAFE_ROUTE].
     */
    data class Error(
        val message: String,
        override val osmSnapshot: String? = null,
        override val osrmUnavailable: Boolean = false,
        val unreachable: Boolean = false,
        val noSafeRoute: Boolean = false,
    ) : RouteOutcome {
        /**
         * Código HTTP del problema de la API (429 = límite de pedidos: la navegación espera antes de volver a pedir).
         * Fuera del constructor: no cambia la igualdad de los errores.
         */
        var status: Int? = null
            internal set
        /**
         * Línea de OSRM sin revisar (`verified = false`) cuando nadie la revisó contra los bloqueos (la API no respondió,
         * falló el pedido cosido o contestó OSRM sin geometría propia). Nunca se muestra así: [withLocalSafeFallback] la
         * revisa con la copia sin conexión ([com.visordatossig.alerta.offline.OfflineStitch]).
         */
        var uncheckedOsrm: Found? = null
            internal set
    }
}

/**
 * S32: la única puerta a una ruta mostrable. Una ruta que no pasó la garantía nunca sale de acá: con la API sin respuesta
 * primero calcula el motor del teléfono con la copia; una línea de OSRM sin revisar se usa solo a través de la copia (OSRM
 * afuera de la red, revisado contra los bloqueos guardados; adentro, el motor). Si nada de eso da una ruta segura, no hay
 * ruta: [RouteOutcome.Error] con [RouteMessages.NO_SAFE_ROUTE]. Nunca devuelve la línea cruda de OSRM.
 */
suspend fun RouteOutcome.withLocalSafeFallback(
    origin: LatLon,
    destination: LatLon,
    offline: com.visordatossig.alerta.offline.OfflineRouteFallback,
): RouteOutcome {
    val candidate: RouteOutcome.Found?
    val unreachable: Boolean
    val status: Int?
    when (this) {
        is RouteOutcome.Found -> {
            if (verified) return this
            candidate = this
            unreachable = false
            status = null
        }
        is RouteOutcome.Error -> {
            candidate = uncheckedOsrm
            if (!this.unreachable && candidate == null) return this
            unreachable = this.unreachable
            status = this.status
        }
        else -> return this
    }
    var outside: RouteOutcome.OutsideNetwork? = null
    if (unreachable) {
        when (val local = offline.route(origin, destination)) {
            is RouteOutcome.Found -> if (local.verified) return local
            is RouteOutcome.NoRoute -> return local
            is RouteOutcome.OutsideNetwork -> outside = local
            else -> Unit
        }
    }
    if (candidate != null) {
        when (val stitched = offline.stitch(origin, destination, candidate)) {
            is RouteOutcome.Found -> if (stitched.verified) return stitched
            is RouteOutcome.NoRoute -> return stitched
            else -> Unit
        }
    } else if (outside != null) {
        return outside
    }
    return RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, osmSnapshot, unreachable = unreachable, noSafeRoute = true)
        .also { it.status = status }
}

object RouteMessages {
    const val NO_SAFE_ROUTE = "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento."
    const val SEARCH_FAILED = "No se pudo buscar la dirección. Probá de nuevo en unos segundos."
    const val SEARCH_TOO_MANY = "Demasiadas búsquedas seguidas. Esperá un momento y probá de nuevo."
    const val NO_ROUTE = "No hay ruta segura ahora. Probá más tarde."
    const val OSRM_DOWN = "El servidor de rutas no respondió: la calculó Alerta Cruceña con su propia red vial."
    /** Ruta del equipo calculada en el teléfono (D43, PT-62). */
    const val OFFLINE = "Sin conexión: la calculó este teléfono con la copia guardada."
    const val OFFLINE_DETAIL = "Puede haber cambios después de esa hora. Con señal se actualiza sola."
    const val NO_COVERAGE_BADGE = "Sin cobertura de incidentes"
    const val PARTIAL_COVERAGE_BADGE = "Cobertura parcial · evita cortes en Santa Cruz"
    const val NO_COVERAGE_API = "No pudimos consultar los cortes vigentes. La ruta se calculó sin datos de calles bloqueadas."

    fun partialCoverage(point: String?): String = when (point) {
        "origen" -> "Tu ubicación queda fuera de la zona monitoreada: evitamos los cortes dentro de Santa Cruz, pero afuera no hay datos de calles bloqueadas."
        "destino" -> "El destino queda fuera de la zona monitoreada: evitamos los cortes dentro de Santa Cruz, pero afuera no hay datos de calles bloqueadas."
        else -> "El origen o el destino quedan fuera de la zona monitoreada: evitamos los cortes dentro de Santa Cruz, pero afuera no hay datos de calles bloqueadas."
    }

    fun outsideCoverage(point: String?): String = when (point) {
        "origen" -> "Tu ubicación queda fuera de la zona con monitoreo de incidentes. La ruta se calculó sin datos de calles bloqueadas."
        "destino" -> "El destino queda fuera de la zona con monitoreo de incidentes. La ruta se calculó sin datos de calles bloqueadas."
        else -> "El origen o el destino quedan fuera de la zona con monitoreo de incidentes. La ruta se calculó sin datos de calles bloqueadas."
    }

    fun outsideNetwork(point: String?): String = when (point) {
        "origen" -> "Tu ubicación queda lejos de las calles de la red vial. Acercate a una calle y volvé a intentar."
        "destino" -> "El destino queda lejos de las calles de la red vial. Elegí un punto sobre una calle."
        else -> "El origen o el destino quedan lejos de las calles de la red vial."
    }
}

/**
 * Ruta segura (PT-24): destino con Photon; ruta con `POST /api/rutas` (canal App) y OSRM solo para lo que queda fuera de
 * la red. S32: nunca una ruta que pase por un bloqueo vigente; lo que no se puede garantizar no se muestra.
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

    /**
     * Ruta unificada con el motor Rust `alerta-core` de la API (`POST /api/rutas` sin `osrm`, igual que Mesa de
     * Escenarios): dentro de cobertura siempre calcula sobre el grafo vial con todas las restricciones vigentes para
     * evitar cualquier calle bloqueada. Si el origen o el destino quedan fuera de cobertura (`FueraDeRed`) pide OSRM
     * (`maps.devhooh.com`) y se lo manda a la API para que cosa el tramo de adentro con el grafo.
     *
     * S32: nunca devuelve una ruta sin revisar. 409 `SinRutaSegura` → [RouteOutcome.Error] con `noSafeRoute`. Si la API
     * no responde (sin red, 502, 503, 504), falla el pedido cosido o contesta OSRM sin geometría propia, la línea de OSRM
     * queda solo como [RouteOutcome.Error.uncheckedOsrm] para [withLocalSafeFallback].
     *
     * [steps]: también las maniobras para navegar (S26): salen de OSRM con puntos de paso sobre la geometría segura
     * del grafo (sin cambiar la geometría) o, si OSRM no encaja, de los giros de la línea.
     */
    suspend fun route(origin: LatLon, destination: LatLon, steps: Boolean = false, preferGraph: Boolean = false): RouteOutcome {
        val request = RutaRequest(
            origen = PuntoLatLon(origin.lat, origin.lon),
            destino = PuntoLatLon(destination.lat, destination.lon),
            osrm = null,
            osrmPrecision = null,
            canal = "App",
            preferirGrafo = if (preferGraph) true else null,
        )
        return when (val result = apiCall { api.ruta(request) }) {
            is ApiResult.Problem -> {
                if (isSinRutaSegura(result)) return noSafeRoute(null).also { it.status = result.status }
                val unreachable = result.status in UNREACHABLE_STATUS
                val candidate = if (unreachable) osrmRoute(origin, destination, steps)?.let { unchecked(it, null, steps) } else null
                RouteOutcome.Error(
                    result.message,
                    osrmUnavailable = unreachable && candidate == null,
                    unreachable = unreachable,
                ).also {
                    it.status = result.status
                    it.uncheckedOsrm = candidate
                }
            }
            is ApiResult.Network -> {
                val candidate = osrmRoute(origin, destination, steps)?.let { unchecked(it, null, steps) }
                RouteOutcome.Error(result.message, osrmUnavailable = candidate == null, unreachable = true).also {
                    it.uncheckedOsrm = candidate
                }
            }
            is ApiResult.Ok -> {
                val data = result.data
                when (data.resultado) {
                    "Ruta" -> when {
                        data.ruta != null -> {
                            val found = RouteOutcome.Found(
                                apiGeometry(data.ruta),
                                data.motor,
                                data.ruta.distanciaM,
                                data.ruta.duracionS,
                                data.fechaInstantaneaOsm,
                                osrmUnavailable = false,
                                data.ruta.tramos.map { RouteSegment(it.idTramo, it.desdeNodo, it.hastaNodo) },
                                withoutIncidentCoverage = data.sinCoberturaIncidentes,
                                partialCoverage = data.coberturaParcial,
                                coverageWarning = coverageWarning(data, data.punto),
                            )
                            if (!steps) found else withManeuvers(found)
                        }
                        // Respuesta OSRM sin geometría propia: la app no mandó ninguna línea, así que la API no revisó
                        // nada. La de OSRM queda solo como candidata para revisarla en el teléfono.
                        data.motor == "osrm" -> noSafeRoute(data.fechaInstantaneaOsm).also {
                            it.uncheckedOsrm = osrmRoute(origin, destination, steps)?.let { o -> unchecked(o, data.fechaInstantaneaOsm, steps) }
                        }
                        else -> RouteOutcome.Error(RouteMessages.NO_ROUTE, data.fechaInstantaneaOsm, osrmUnavailable = false)
                    }
                    "SinRuta" -> RouteOutcome.NoRoute(data.fechaInstantaneaOsm, osrmUnavailable = false)
                    "FueraDeRed" -> {
                        val osrm = osrmRoute(origin, destination, steps)
                            ?: return RouteOutcome.OutsideNetwork(data.punto, data.nearestCm, data.fechaInstantaneaOsm, osrmUnavailable = true)
                        val candidate = unchecked(osrm, data.fechaInstantaneaOsm, steps)
                        // Reenviamos la geometría de OSRM a la API para que el tramo que entra a Santa Cruz
                        // se calcule con Rust alerta-core evitando todos los cortes validados.
                        val stitched = apiCall {
                            api.ruta(
                                RutaRequest(
                                    origen = PuntoLatLon(origin.lat, origin.lon),
                                    destino = PuntoLatLon(destination.lat, destination.lon),
                                    osrm = osrm.geometry,
                                    osrmPrecision = 6,
                                    canal = "App",
                                    preferirGrafo = true,
                                )
                            )
                        }
                        when (stitched) {
                            is ApiResult.Ok -> {
                                val data2 = stitched.data
                                val snapshot = data2.fechaInstantaneaOsm ?: data.fechaInstantaneaOsm
                                when {
                                    data2.resultado == "SinRuta" -> RouteOutcome.NoRoute(snapshot, osrmUnavailable = false)
                                    data2.resultado == "Ruta" && data2.ruta != null -> {
                                        val found = RouteOutcome.Found(
                                            geometry = apiGeometry(data2.ruta),
                                            motor = data2.motor,
                                            distanceM = data2.ruta.distanciaM,
                                            durationS = data2.ruta.duracionS,
                                            osmSnapshot = snapshot,
                                            osrmUnavailable = false,
                                            tramos = data2.ruta.tramos.map { RouteSegment(it.idTramo, it.desdeNodo, it.hastaNodo) },
                                            withoutIncidentCoverage = data2.sinCoberturaIncidentes,
                                            partialCoverage = data2.coberturaParcial,
                                            coverageWarning = coverageWarning(data2, data2.punto ?: data.punto),
                                        )
                                        if (!steps) found else withManeuvers(found)
                                    }
                                    // OSRM sin revisar (API anterior a C8): solo candidata.
                                    else -> noSafeRoute(snapshot).also { it.uncheckedOsrm = candidate }
                                }
                            }
                            is ApiResult.Problem -> {
                                if (isSinRutaSegura(stitched)) {
                                    noSafeRoute(data.fechaInstantaneaOsm).also { it.status = stitched.status }
                                } else {
                                    noSafeRoute(data.fechaInstantaneaOsm, unreachable = stitched.status in UNREACHABLE_STATUS).also {
                                        it.status = stitched.status
                                        it.uncheckedOsrm = candidate
                                    }
                                }
                            }
                            is ApiResult.Network -> noSafeRoute(data.fechaInstantaneaOsm, unreachable = true).also { it.uncheckedOsrm = candidate }
                        }
                    }
                    else -> RouteOutcome.Error(RouteMessages.NO_ROUTE, data.fechaInstantaneaOsm, osrmUnavailable = false)
                }
            }
        }
    }

    private fun apiGeometry(ruta: RutaGrafo): List<LatLon> =
        ruta.geometria.coordinates.mapNotNull { c -> if (c.size >= 2) LatLon(c[1], c[0]) else null }

    private fun coverageWarning(data: RutaData, point: String?): String? = when {
        data.coberturaParcial -> RouteMessages.partialCoverage(point)
        data.sinCoberturaIncidentes -> RouteMessages.outsideCoverage(point)
        else -> null
    }

    /** 409 problem+json con `codigo: "SinRutaSegura"` (contrato C8). */
    private fun isSinRutaSegura(problem: ApiResult.Problem): Boolean = problem.status == 409 && problem.code == SIN_RUTA_SEGURA

    private fun noSafeRoute(osmSnapshot: String?, unreachable: Boolean = false) =
        RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, osmSnapshot, unreachable = unreachable, noSafeRoute = true)

    /** La línea de OSRM tal cual (`verified = false`): candidata para revisar en el teléfono, nunca para mostrar. */
    private fun unchecked(osrm: OsrmGeometry, osmSnapshot: String?, steps: Boolean): RouteOutcome.Found =
        buildOsrmFound(osrm, osmSnapshot, steps, withoutIncidentCoverage = true, coverageWarning = null).copy(verified = false)

    private fun buildOsrmFound(
        osrm: OsrmGeometry,
        osmSnapshot: String?,
        steps: Boolean,
        withoutIncidentCoverage: Boolean,
        coverageWarning: String?,
    ): RouteOutcome.Found {
        val found = RouteOutcome.Found(
            geometry = osrm.points,
            motor = "osrm",
            distanceM = osrm.distance,
            durationS = osrm.duration,
            osmSnapshot = osmSnapshot,
            osrmUnavailable = false,
            withoutIncidentCoverage = withoutIncidentCoverage,
            coverageWarning = coverageWarning,
        )
        if (!steps) return found
        val line = RouteLine(osrm.points)
        val own = osrm.route?.let { OsrmManeuvers.from(it, line) }
        return if (own != null) found.copy(maneuvers = own, maneuverSource = ManeuverSource.Osrm)
        else found.copy(maneuvers = GeometryManeuvers.derive(line), maneuverSource = ManeuverSource.Geometry)
    }

    /**
     * Maniobras para una geometría que no salió de OSRM (la de la API o la del teléfono sin conexión): OSRM con puntos de
     * paso sobre ella (`waypoints=0;N`, una sola etapa) o, si no responde o sus pasos no encajan, los giros de la línea.
     */
    suspend fun withManeuvers(found: RouteOutcome.Found): RouteOutcome.Found {
        if (found.geometry.size < 2) return found.copy(maneuvers = emptyList(), maneuverSource = ManeuverSource.Geometry)
        val line = RouteLine(found.geometry)
        val via = ViaPoints.sample(line)
        val coordinates = via.joinToString(";") { String.format(Locale.ROOT, "%.6f,%.6f", it.lon, it.lat) }
        val response = try {
            mapServer.rutaConPasos(coordinates, waypoints = "0;${via.size - 1}")
        } catch (_: IOException) {
            null
        } catch (_: SerializationException) {
            null
        }
        val body = response?.takeIf { it.isSuccessful }?.body()?.takeIf { it.code == "Ok" }
        val steps = body?.routes?.firstOrNull()?.let { OsrmManeuvers.from(it, line) }
        return if (steps != null) found.copy(maneuvers = steps, maneuverSource = ManeuverSource.OsrmVia)
        else found.copy(maneuvers = GeometryManeuvers.derive(line), maneuverSource = ManeuverSource.Geometry)
    }

    private companion object {
        /** La API no está (proxy sin servicio, caída o sin grafo cargado): se calcula en el teléfono con la copia. */
        val UNREACHABLE_STATUS = setOf(502, 503, 504)
        /** `codigo` del 409 de `POST /api/rutas` cuando no hay ruta que evite los bloqueos (contrato C8). */
        const val SIN_RUTA_SEGURA = "SinRutaSegura"
    }

    private data class OsrmGeometry(
        val geometry: String,
        val points: List<LatLon>,
        val distance: Double?,
        val duration: Double?,
        /** La respuesta completa (con `legs[].steps` si se pidieron). */
        val route: OsrmRuta?,
    )

    /** Null si OSRM no respondió con una ruta usable (paso 4 del plan §5.2: se pide solo a la API). */
    private suspend fun osrmRoute(origin: LatLon, destination: LatLon, steps: Boolean): OsrmGeometry? {
        val coordinates = String.format(Locale.ROOT, "%.6f,%.6f;%.6f,%.6f", origin.lon, origin.lat, destination.lon, destination.lat)
        val response = try {
            if (steps) mapServer.rutaConPasos(coordinates) else mapServer.ruta(coordinates)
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
        return OsrmGeometry(geometry, points, first.distance, first.duration, first)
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
