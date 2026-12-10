package com.visordatossig.alerta.nav

import com.visordatossig.alerta.route.LatLon
import kotlin.math.asin
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

/** Geometría sobre la esfera para la navegación (S26). Radio medio 6 371 km, como [com.visordatossig.alerta.ui.modes.RadarModel]. */
object Geo {
    const val EARTH_RADIUS_M = 6_371_000.0

    /** Distancia por haversine. */
    fun distanceM(a: LatLon, b: LatLon): Double {
        val dLat = Math.toRadians(b.lat - a.lat)
        val dLon = Math.toRadians(b.lon - a.lon)
        val h = sin(dLat / 2).pow(2) + cos(Math.toRadians(a.lat)) * cos(Math.toRadians(b.lat)) * sin(dLon / 2).pow(2)
        return 2 * EARTH_RADIUS_M * asin(sqrt(h.coerceIn(0.0, 1.0)))
    }

    /** Rumbo inicial de [a] a [b], de 0 (norte) a 360, en sentido horario. */
    fun bearingDeg(a: LatLon, b: LatLon): Double {
        val φ1 = Math.toRadians(a.lat)
        val φ2 = Math.toRadians(b.lat)
        val dλ = Math.toRadians(b.lon - a.lon)
        val y = sin(dλ) * cos(φ2)
        val x = cos(φ1) * sin(φ2) - sin(φ1) * cos(φ2) * cos(dλ)
        return (Math.toDegrees(atan2(y, x)) + 360.0) % 360.0
    }

    /** Giro de [from] a [to] en (-180, 180]: positivo = a la derecha. */
    fun turnDeg(from: Double, to: Double): Double {
        var d = (to - from) % 360.0
        if (d <= -180.0) d += 360.0
        if (d > 180.0) d -= 360.0
        return d
    }
}

/** Proyección de un punto sobre la línea: [alongM] recorrido desde el inicio, [offsetM] distancia a la línea. */
data class Snap(val point: LatLon, val segment: Int, val alongM: Double, val offsetM: Double, val bearingDeg: Double)

/** Polilínea de la ruta con las distancias acumuladas de cada vértice. */
class RouteLine(val points: List<LatLon>) {
    private val cumulative: DoubleArray = DoubleArray(points.size).also { acc ->
        for (i in 1 until points.size) acc[i] = acc[i - 1] + Geo.distanceM(points[i - 1], points[i])
    }

    val lengthM: Double get() = if (cumulative.isEmpty()) 0.0 else cumulative.last()

    /** Distancia acumulada hasta el vértice [index]. */
    fun alongOf(index: Int): Double = cumulative[index]

    /**
     * Punto de la línea más cercano a [p]. Con [hintAlongM] (lo recorrido en la posición anterior) se prefiere el tramo
     * que se está manejando cuando la ruta pasa dos veces cerca del mismo lugar.
     */
    fun snap(p: LatLon, hintAlongM: Double? = null): Snap {
        require(points.isNotEmpty()) { "ruta vacía" }
        val best = snapWithin(p, 0.0, Double.MAX_VALUE)
        if (hintAlongM == null) return best
        val near = snapWithin(p, hintAlongM - HINT_BACK_M, hintAlongM + HINT_AHEAD_M)
        return if (near.offsetM <= best.offsetM + HINT_SLACK_M) near else best
    }

    /** Como [snap], solo con los tramos entre [minAlongM] y [maxAlongM] de recorrido. */
    fun snapWithin(p: LatLon, minAlongM: Double, maxAlongM: Double): Snap {
        require(points.isNotEmpty()) { "ruta vacía" }
        if (points.size == 1) return Snap(points[0], 0, 0.0, Geo.distanceM(p, points[0]), 0.0)
        var best: Snap? = null
        val cosLat = cos(Math.toRadians(p.lat))
        for (i in 0 until points.size - 1) {
            val segStart = cumulative[i]
            val segEnd = cumulative[i + 1]
            if (segEnd < minAlongM || segStart > maxAlongM) continue
            val a = points[i]
            val b = points[i + 1]
            // Plano local alrededor de p (metros).
            val ax = (a.lon - p.lon) * cosLat * M_PER_DEG
            val ay = (a.lat - p.lat) * M_PER_DEG
            val bx = (b.lon - p.lon) * cosLat * M_PER_DEG
            val by = (b.lat - p.lat) * M_PER_DEG
            val dx = bx - ax
            val dy = by - ay
            val len2 = dx * dx + dy * dy
            var t = if (len2 == 0.0) 0.0 else (-(ax * dx + ay * dy) / len2).coerceIn(0.0, 1.0)
            // Recortar a la ventana pedida.
            val segLen = segEnd - segStart
            if (segLen > 0) {
                val tMin = ((minAlongM - segStart) / segLen).coerceIn(0.0, 1.0)
                val tMax = ((maxAlongM - segStart) / segLen).coerceIn(0.0, 1.0)
                t = t.coerceIn(tMin, tMax)
            }
            val q = LatLon(a.lat + (b.lat - a.lat) * t, a.lon + (b.lon - a.lon) * t)
            val offset = Geo.distanceM(p, q)
            if (best == null || offset < best.offsetM - 1e-9) {
                best = Snap(q, i, segStart + segLen * t, offset, Geo.bearingDeg(a, b))
            }
        }
        return best ?: Snap(points.last(), points.size - 2, lengthM, Geo.distanceM(p, points.last()), Geo.bearingDeg(points[points.size - 2], points.last()))
    }

    /** Punto a [alongM] metros del inicio (recortado a la línea). */
    fun pointAt(alongM: Double): LatLon {
        if (points.size == 1 || alongM <= 0) return points.first()
        if (alongM >= lengthM) return points.last()
        val i = segmentAt(alongM)
        val segLen = cumulative[i + 1] - cumulative[i]
        val t = if (segLen == 0.0) 0.0 else (alongM - cumulative[i]) / segLen
        val a = points[i]
        val b = points[i + 1]
        return LatLon(a.lat + (b.lat - a.lat) * t, a.lon + (b.lon - a.lon) * t)
    }

    /** Rumbo del tramo que contiene [alongM]. */
    fun bearingAt(alongM: Double): Double {
        if (points.size < 2) return 0.0
        val i = segmentAt(alongM.coerceIn(0.0, lengthM))
        return Geo.bearingDeg(points[i], points[i + 1])
    }

    /** La parte de la línea entre [fromAlongM] y [toAlongM], con los puntos de corte interpolados. */
    fun slice(fromAlongM: Double, toAlongM: Double = Double.MAX_VALUE): List<LatLon> {
        if (points.size < 2) return points
        val from = fromAlongM.coerceIn(0.0, lengthM)
        val to = toAlongM.coerceIn(from, lengthM)
        val out = ArrayList<LatLon>()
        out += pointAt(from)
        for (i in points.indices) {
            if (cumulative[i] > from && cumulative[i] < to) out += points[i]
        }
        val end = pointAt(to)
        if (out.last() != end) out += end
        return out
    }

    /** Índice del tramo (de 0 a size-2) que contiene [alongM]. */
    private fun segmentAt(alongM: Double): Int {
        var lo = 0
        var hi = points.size - 2
        while (lo < hi) {
            val mid = (lo + hi + 1) / 2
            if (cumulative[mid] <= alongM) lo = mid else hi = mid - 1
        }
        return lo
    }

    private companion object {
        val M_PER_DEG = Math.toRadians(1.0) * Geo.EARTH_RADIUS_M
        const val HINT_BACK_M = 30.0
        const val HINT_AHEAD_M = 300.0
        const val HINT_SLACK_M = 15.0
    }
}
