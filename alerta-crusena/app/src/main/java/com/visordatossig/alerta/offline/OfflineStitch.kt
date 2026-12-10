package com.visordatossig.alerta.offline

import com.visordatossig.alerta.nav.Geo
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import kotlin.math.abs
import kotlin.math.ceil

/** La red vial de la copia sin conexión, vista por [OfflineStitch]. */
interface LocalNetwork {
    /** True si [p] se ajusta a la red (a la distancia máxima de ajuste de la API). */
    fun inNetwork(p: LatLon): Boolean

    /** [p] si se ajusta a un tramo de la red que no está bloqueado ahora; null si no. */
    fun freePoint(p: LatLon): LatLon?

    /** Ruta del motor con todas las restricciones de la copia (como `POST /api/rutas` con motor `grafo`). */
    suspend fun route(from: LatLon, to: LatLon): RouteOutcome
}

/**
 * S32 sin conexión: ruta con la línea de OSRM cuando el origen o el destino quedan fuera de la red, con la regla de la
 * API (`RuteoHibrido.CalcularParcial`): OSRM solo afuera, el tramo de adentro con el motor del teléfono y las restricciones
 * guardadas. Lo que queda de OSRM se revisa contra los bloqueos guardados ([BlockCrossing]); si pasa por uno (o el motor no
 * puede calcular el tramo de adentro), no hay ruta: nunca se muestra la línea cruda de OSRM.
 */
object OfflineStitch {
    /** Como `RuteoHibrido.PasoDensificacionM`. */
    private const val SAMPLE_M = 150.0
    /** Como `RuteoHibrido.VelocidadExternaMps`: 40 km/h fuera de la red. */
    private const val OUTSIDE_SPEED_MPS = 40.0 / 3.6

    suspend fun resolve(
        origin: LatLon,
        destination: LatLon,
        osrm: RouteOutcome.Found,
        network: LocalNetwork,
        blocked: List<List<LatLon>>,
        offline: OfflineCalculation,
        snapshot: String?,
    ): RouteOutcome {
        val originIn = network.inNetwork(origin)
        val destinationIn = network.inNetwork(destination)
        if (originIn && destinationIn) return network.route(origin, destination)
        val point = when {
            !originIn && !destinationIn -> null
            !originIn -> "origen"
            else -> "destino"
        }
        val noSafe = RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, snapshot, noSafeRoute = true)
        val sampled = densify(osrm.geometry, SAMPLE_M)
        if (sampled.size < 2) return noSafe

        var first = if (originIn) 0 else -1
        var entry = origin
        if (!originIn) {
            for (i in sampled.indices) {
                val free = network.freePoint(sampled[i]) ?: continue
                first = i
                entry = free
                break
            }
        }
        var last = if (destinationIn) sampled.size - 1 else -1
        var exit = destination
        if (first >= 0 && !destinationIn) {
            for (i in sampled.size - 1 downTo first) {
                val free = network.freePoint(sampled[i]) ?: continue
                last = i
                exit = free
                break
            }
        }

        if (first < 0 || last <= first) {
            // OSRM no entra a la red: se muestra solo si no pasa por ningún bloqueo guardado.
            if (BlockCrossing.crosses(osrm.geometry, blocked)) return noSafe
            return osrm.copy(
                osmSnapshot = osrm.osmSnapshot ?: snapshot,
                withoutIncidentCoverage = true,
                partialCoverage = false,
                coverageWarning = RouteMessages.outsideCoverage(point),
                offline = offline,
                verified = true,
            )
        }

        val inner = when (val r = network.route(entry, exit)) {
            is RouteOutcome.Found -> r
            is RouteOutcome.NoRoute -> return RouteOutcome.NoRoute(snapshot, false, offline)
            else -> return noSafe
        }
        val prefix = if (originIn) emptyList() else sampled.subList(0, first + 1)
        val suffix = if (destinationIn) emptyList() else sampled.subList(last, sampled.size)
        if (BlockCrossing.crosses(prefix, blocked) || BlockCrossing.crosses(suffix, blocked)) return noSafe

        val stitched = ArrayList<LatLon>(prefix.size + inner.geometry.size + suffix.size)
        appendWithoutDuplicates(stitched, prefix)
        appendWithoutDuplicates(stitched, inner.geometry)
        appendWithoutDuplicates(stitched, suffix)
        if (stitched.size == 1) stitched += stitched[0]
        val outsideM = length(prefix) + length(suffix)
        return RouteOutcome.Found(
            geometry = stitched,
            motor = "grafo",
            distanceM = Math.round((outsideM + (inner.distanceM ?: 0.0)) * 100.0) / 100.0,
            durationS = Math.round((outsideM / OUTSIDE_SPEED_MPS + (inner.durationS ?: 0.0)) * 10.0) / 10.0,
            osmSnapshot = inner.osmSnapshot ?: snapshot,
            osrmUnavailable = false,
            tramos = inner.tramos,
            offline = offline,
            withoutIncidentCoverage = true,
            partialCoverage = true,
            coverageWarning = RouteMessages.partialCoverage(point),
            verified = true,
        )
    }

    /** Como `RuteoHibrido.Densificar`: puntos intermedios para que no haya saltos de más de [maxStepM]. */
    internal fun densify(line: List<LatLon>, maxStepM: Double): List<LatLon> {
        if (line.isEmpty()) return emptyList()
        val result = ArrayList<LatLon>(line.size)
        result += line[0]
        for (i in 1 until line.size) {
            val a = line[i - 1]
            val b = line[i]
            val d = Geo.distanceM(a, b)
            if (d > maxStepM) {
                val steps = ceil(d / maxStepM).toInt()
                for (k in 1 until steps) {
                    val f = k.toDouble() / steps
                    result += LatLon(a.lat + (b.lat - a.lat) * f, a.lon + (b.lon - a.lon) * f)
                }
            }
            result += b
        }
        return result
    }

    private fun appendWithoutDuplicates(target: MutableList<LatLon>, piece: List<LatLon>) {
        for (p in piece) {
            val last = target.lastOrNull()
            if (last != null && abs(last.lat - p.lat) < 1e-6 && abs(last.lon - p.lon) < 1e-6) continue
            target += p
        }
    }

    private fun length(points: List<LatLon>): Double = (1 until points.size).sumOf { Geo.distanceM(points[it - 1], points[it]) }
}
