package com.visordatossig.alerta.nav

import com.visordatossig.alerta.map.BBox
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.route.LatLon
import kotlin.math.cos

/** Un incidente validado sobre la ruta que falta: [aheadM] metros por delante, a [offsetM] de la línea. */
data class IncidentOnRoute(val incident: PublicIncident, val aheadM: Double, val offsetM: Double)

/** Incidentes validados (mapa público) sobre la ruta que falta recorrer (S26). */
object IncidentsOnRoute {
    const val MAX_OFFSET_M = 50.0
    /** Un incidente un poco por detrás (precisión del GPS) todavía cuenta. */
    private const val BEHIND_M = 20.0

    fun match(incidents: List<PublicIncident>, line: RouteLine, fromAlongM: Double, maxOffsetM: Double = MAX_OFFSET_M): List<IncidentOnRoute> {
        if (line.points.size < 2) return emptyList()
        return incidents.mapNotNull { i ->
            val snap = line.snapWithin(LatLon(i.lat, i.lon), fromAlongM - BEHIND_M, Double.MAX_VALUE)
            if (snap.offsetM > maxOffsetM) null
            else IncidentOnRoute(i, (snap.alongM - fromAlongM).coerceAtLeast(0.0), snap.offsetM)
        }.sortedBy { it.aheadM }
    }

    /** Caja de los puntos con [padM] metros de margen; null sin puntos. */
    fun bboxAround(points: List<LatLon>, padM: Double = 100.0): BBox? {
        if (points.isEmpty()) return null
        val minLat = points.minOf { it.lat }
        val maxLat = points.maxOf { it.lat }
        val dLat = padM / M_PER_DEG
        val dLon = padM / (M_PER_DEG * cos(Math.toRadians((minLat + maxLat) / 2)))
        return BBox(points.minOf { it.lon } - dLon, minLat - dLat, points.maxOf { it.lon } + dLon, maxLat + dLat)
    }

    private val M_PER_DEG = Math.toRadians(1.0) * Geo.EARTH_RADIUS_M
}

/** Por qué se cambia sola la ruta durante el viaje. */
enum class SwitchReason {
    /** La ruta nueva no pasa por un incidente confirmado que sí está en la actual. */
    AvoidsIncident,
    /** La API desvía por su grafo (un corte validado nuevo) por otro camino. */
    NewRestriction,
    /** La ruta actual pasa por un tramo bloqueado de la copia sin conexión y la nueva (revisada) no. */
    AvoidsBlock,
}

object RouteSwitch {
    /** Puntos de la ruta nueva a más de esto de la actual cuentan como camino distinto. */
    private const val APART_M = 40.0
    /** Largo mínimo de camino distinto para que sea otra ruta (no una diferencia de dibujo). */
    private const val DIVERGENT_M = 100.0
    private const val SAMPLE_M = 20.0

    /**
     * Null: se sigue con la ruta actual. S32: solo se adopta un [candidate] revisado (`verified`). [currentBlocked]: la
     * copia sin conexión muestra que lo que falta de la ruta actual pasa por un tramo bloqueado; entonces (o con un
     * incidente confirmado en la ruta y un desvío del grafo) basta con que el candidato se aparte de la ruta actual, aunque
     * sea menos de los 100 m de [diverges]: un desvío corto alrededor de un bloqueo también se toma.
     */
    fun decide(
        current: RouteLine,
        fromAlongM: Double,
        hits: List<IncidentOnRoute>,
        candidate: NavRoute,
        currentBlocked: Boolean = false,
    ): SwitchReason? {
        if (!candidate.verified || candidate.line.points.size < 2) return null
        if (hits.isNotEmpty()) {
            val stillHit = hits.any { candidate.line.snap(LatLon(it.incident.lat, it.incident.lon)).offsetM <= IncidentsOnRoute.MAX_OFFSET_M }
            if (!stillHit) return SwitchReason.AvoidsIncident
        }
        val remaining = RouteLine(current.slice(fromAlongM))
        if (currentBlocked && departs(remaining, candidate.line)) return SwitchReason.AvoidsBlock
        if (candidate.motor == "grafo" && !candidate.osrmUnavailable) {
            if (diverges(remaining, candidate.line)) return SwitchReason.NewRestriction
            if (hits.isNotEmpty() && departs(remaining, candidate.line)) return SwitchReason.NewRestriction
        }
        return null
    }

    /** True si algún punto de [candidate] (cada 20 m) queda a más de 40 m de [current]: toma otro camino, aunque sea corto. */
    fun departs(current: RouteLine, candidate: RouteLine): Boolean {
        if (current.points.size < 2 || candidate.points.size < 2) return candidate.points.size >= 2
        val length = candidate.lengthM
        var d = 0.0
        while (d <= length) {
            if (current.snap(candidate.pointAt(d)).offsetM > APART_M) return true
            d += SAMPLE_M
        }
        return false
    }

    /** True si [candidate] recorre al menos 100 m a más de 40 m de [current]. */
    fun diverges(current: RouteLine, candidate: RouteLine): Boolean {
        if (current.points.size < 2 || candidate.points.size < 2) return candidate.points.size >= 2
        var apart = 0.0
        var d = 0.0
        val length = candidate.lengthM
        while (d <= length) {
            if (current.snap(candidate.pointAt(d)).offsetM > APART_M) apart += SAMPLE_M
            if (apart >= DIVERGENT_M) return true
            d += SAMPLE_M
        }
        return false
    }
}

/**
 * Avisos de voz por maniobra (S26): «En 300 metros, …» (800 m a más de 60 km/h), «En 100 metros, …» y la indicación sola
 * al llegar (a 30 m). Cada momento se dice una vez; la llegada la dice [Instructions.ARRIVED], no esta clase.
 */
class Announcements {
    private var key: Maneuver? = null
    private var stage = 0

    fun update(next: Maneuver?, distanceM: Double?, speedMps: Double?): String? {
        if (next == null || distanceM == null) return null
        if (next != key) {
            key = next
            stage = 0
        }
        val prepare = if ((speedMps ?: 0.0) > FAST_MPS) PREPARE_FAST_M else PREPARE_M
        return when {
            distanceM <= NOW_M -> if (stage < 3) {
                stage = 3
                if (next.type == ManeuverType.Arrive) null else Instructions.spokenText(next)
            } else null
            distanceM <= NEAR_M -> if (stage < 2) {
                stage = 2
                Instructions.spokenCue(distanceM, next)
            } else null
            distanceM <= prepare -> if (stage < 1) {
                stage = 1
                Instructions.spokenCue(distanceM, next)
            } else null
            else -> null
        }
    }

    private companion object {
        const val FAST_MPS = 60.0 / 3.6
        const val PREPARE_M = 300.0
        const val PREPARE_FAST_M = 800.0
        const val NEAR_M = 100.0
        const val NOW_M = 30.0
    }
}
