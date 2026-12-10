package com.visordatossig.alerta.nav

import com.visordatossig.alerta.network.OsrmRuta
import com.visordatossig.alerta.network.OsrmStep
import com.visordatossig.alerta.route.LatLon
import kotlin.math.abs
import kotlin.math.floor

/** Maniobras de una respuesta de OSRM con `steps=true` (S26). */
object OsrmManeuvers {
    /**
     * Ubica cada paso sobre [line] (en orden, sin volver atrás). Los arribos y salidas intermedios de una ruta con varios
     * tramos se descartan. Null si no hay pasos o si alguno queda a más de [maxOffsetM] de la línea: los pasos son de
     * otra ruta y no sirven para guiar sobre esta.
     */
    fun from(route: OsrmRuta, line: RouteLine, maxOffsetM: Double = 35.0): List<Maneuver>? {
        if (line.points.size < 2) return null
        val legs = route.legs
        val steps = legs.flatMapIndexed { li, leg ->
            leg.steps.filter { s ->
                val type = s.maneuver.type
                !(type == "depart" && li > 0) && !(type == "arrive" && li < legs.size - 1)
            }
        }
        if (steps.isEmpty()) return null
        val out = ArrayList<Maneuver>(steps.size)
        var along = 0.0
        steps.forEachIndexed { i, step ->
            val loc = step.maneuver.location
            if (loc.size < 2) return null
            val p = LatLon(loc[1], loc[0])
            val snap = line.snapWithin(p, along, Double.MAX_VALUE)
            if (snap.offsetM > maxOffsetM) return null
            along = snap.alongM
            val type = ManeuverMapping.type(step.maneuver.type)
            val street = if (type == ManeuverType.Roundabout) {
                steps.getOrNull(i + 1)?.takeIf { ManeuverMapping.type(it.maneuver.type) == ManeuverType.ExitRoundabout }?.let(::streetOf)
                    ?: streetOf(step)
            } else streetOf(step)
            out += Maneuver(type, ManeuverMapping.direction(step.maneuver.modifier), p, street, along, step.maneuver.exit)
        }
        return out
    }

    private fun streetOf(step: OsrmStep): String? =
        step.name?.trim()?.takeIf { it.isNotEmpty() } ?: step.ref?.trim()?.takeIf { it.isNotEmpty() }
}

/** Giros sacados de la geometría cuando OSRM no da maniobras que encajen (S26). */
object GeometryManeuvers {
    /** Un cambio de rumbo mayor que este es un giro. */
    const val TURN_DEG = 35.0
    /** Rumbo medido a esta distancia antes y después de cada vértice (suaviza esquinas dibujadas con muchos puntos). */
    private const val WINDOW_M = 20.0
    /** Vértices con giro a menos de esto entre sí son el mismo giro. */
    private const val CLUSTER_M = 30.0
    /** Los extremos no son giros. */
    private const val EDGE_M = 10.0

    fun derive(line: RouteLine): List<Maneuver> {
        val pts = line.points
        if (pts.isEmpty()) return emptyList()
        val out = ArrayList<Maneuver>()
        out += Maneuver(ManeuverType.Depart, null, pts.first(), null, 0.0)
        val length = line.lengthM
        data class Candidate(val index: Int, val along: Double, val turn: Double)
        val candidates = ArrayList<Candidate>()
        for (i in 1 until pts.size - 1) {
            val along = line.alongOf(i)
            if (along < EDGE_M || along > length - EDGE_M) continue
            val before = Geo.bearingDeg(line.pointAt(along - WINDOW_M), pts[i])
            val after = Geo.bearingDeg(pts[i], line.pointAt(along + WINDOW_M))
            val turn = Geo.turnDeg(before, after)
            if (abs(turn) > TURN_DEG) candidates += Candidate(i, along, turn)
        }
        var cluster = ArrayList<Candidate>()
        fun flush() {
            val best = cluster.maxByOrNull { abs(it.turn) } ?: return
            ManeuverMapping.direction(best.turn)?.let { out += Maneuver(ManeuverType.Turn, it, pts[best.index], null, best.along) }
            cluster = ArrayList()
        }
        for (c in candidates) {
            if (cluster.isNotEmpty() && c.along - cluster.last().along > CLUSTER_M) flush()
            cluster += c
        }
        flush()
        if (pts.size >= 2) out += Maneuver(ManeuverType.Arrive, null, pts.last(), null, length)
        return out
    }
}

/** Puntos de paso sobre una geometría para pedirle a OSRM sus maniobras (S26). */
object ViaPoints {
    /** Inicio, hasta [maxVia] puntos intermedios repartidos parejo (cada [minSpacingM] como mínimo aproximado) y fin. */
    fun sample(line: RouteLine, maxVia: Int = 20, minSpacingM: Double = 300.0): List<LatLon> {
        val pts = line.points
        if (pts.size < 2) return pts
        val length = line.lengthM
        val k = (floor(length / minSpacingM + 0.5).toInt() - 1).coerceIn(0, maxVia)
        val step = length / (k + 1)
        return buildList {
            add(pts.first())
            for (j in 1..k) add(line.pointAt(step * j))
            add(pts.last())
        }
    }
}
