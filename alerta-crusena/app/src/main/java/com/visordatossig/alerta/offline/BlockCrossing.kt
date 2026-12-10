package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.atanh
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.cosh
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sinh
import kotlin.math.sqrt

/**
 * S32: ¿una línea (la de OSRM o la ruta actual) pasa por un tramo bloqueado? La misma regla que la API
 * (`CruceRestricciones` de `RuteoGeometria.cs`, en UTM 20S): cruza el interior del tramo (sin 1 m de cada punta) o alguna
 * muestra del tramo queda a [TOLERANCE_M] o menos de la línea y la línea corre casi paralela (30° o menos) en ese lugar.
 */
object BlockCrossing {
    /** `Ruteo__ToleranciaMetros` por defecto de la API. */
    const val TOLERANCE_M = 15.0
    private const val END_TRIM_M = 1.0
    private val COS_30 = cos(Math.PI / 6)

    fun crosses(route: List<LatLon>, blocked: List<List<LatLon>>, toleranceM: Double = TOLERANCE_M): Boolean {
        if (route.isEmpty() || blocked.isEmpty()) return false
        val line = route.map(Utm20S::project)
        val minX = line.minOf { it.x } - toleranceM
        val maxX = line.maxOf { it.x } + toleranceM
        val minY = line.minOf { it.y } - toleranceM
        val maxY = line.maxOf { it.y } + toleranceM
        for (tramo in blocked) {
            if (tramo.isEmpty()) continue
            val points = tramo.map(Utm20S::project)
            if (points.maxOf { it.x } < minX || points.minOf { it.x } > maxX || points.maxOf { it.y } < minY || points.minOf { it.y } > maxY) continue
            if (crossesInterior(points, line)) return true
            for ((sample, direction) in samples(points, toleranceM)) if (nearAndParallel(sample, direction, line, toleranceM)) return true
        }
        return false
    }

    internal data class P(val x: Double, val y: Double)

    private fun distance(a: P, b: P) = sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y))

    private fun crossesInterior(points: List<P>, line: List<P>): Boolean {
        if (points.size < 2 || line.size < 2) return false
        val trimmed = trimEnds(points, END_TRIM_M)
        if (trimmed.size < 2) return false
        for (i in 1 until trimmed.size) for (j in 1 until line.size) {
            if (segmentsCross(trimmed[i - 1], trimmed[i], line[j - 1], line[j])) return true
        }
        return false
    }

    private fun cumulative(points: List<P>): DoubleArray = DoubleArray(points.size).also { acc ->
        for (i in 1 until points.size) acc[i] = acc[i - 1] + distance(points[i - 1], points[i])
    }

    private fun trimEnds(points: List<P>, trimM: Double): List<P> {
        val acc = cumulative(points)
        val length = acc.last()
        if (length <= 0) return emptyList()
        val start = min(trimM, length * 0.25)
        val end = max(length - trimM, length * 0.75)
        if (end <= start) return emptyList()
        val result = mutableListOf(pointAt(points, acc, start).first)
        for (i in 1 until points.size - 1) if (acc[i] > start && acc[i] < end) result += points[i]
        result += pointAt(points, acc, end).first
        return result
    }

    private fun segmentsCross(a: P, b: P, c: P, d: P): Boolean {
        val eps = 1e-9
        fun cross(o: P, p: P, q: P) = (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x)
        fun inBox(p: P, q: P, r: P) = r.x >= min(p.x, q.x) - eps && r.x <= max(p.x, q.x) + eps &&
            r.y >= min(p.y, q.y) - eps && r.y <= max(p.y, q.y) + eps
        val d1 = cross(a, b, c)
        val d2 = cross(a, b, d)
        val d3 = cross(c, d, a)
        val d4 = cross(c, d, b)
        if (((d1 > eps && d2 < -eps) || (d1 < -eps && d2 > eps)) && ((d3 > eps && d4 < -eps) || (d3 < -eps && d4 > eps))) return true
        if (abs(d1) <= eps && inBox(a, b, c)) return true
        if (abs(d2) <= eps && inBox(a, b, d)) return true
        if (abs(d3) <= eps && inBox(c, d, a)) return true
        if (abs(d4) <= eps && inBox(c, d, b)) return true
        return false
    }

    private fun nearAndParallel(p: P, direction: P, line: List<P>, toleranceM: Double): Boolean {
        if (line.size == 1) return false
        val directionLength = sqrt(direction.x * direction.x + direction.y * direction.y)
        for (i in 1 until line.size) {
            val a = line[i - 1]
            val b = line[i]
            val dx = b.x - a.x
            val dy = b.y - a.y
            val length2 = dx * dx + dy * dy
            if (length2 <= 0) continue
            val t = (((p.x - a.x) * dx + (p.y - a.y) * dy) / length2).coerceIn(0.0, 1.0)
            if (distance(p, P(a.x + t * dx, a.y + t * dy)) > toleranceM) continue
            if (directionLength <= 0) return true
            val c = abs(dx * direction.x + dy * direction.y) / (sqrt(length2) * directionLength)
            if (c >= COS_30) return true
        }
        return false
    }

    /** Muestras del interior del tramo con la dirección de la pieza en la que caen (`CruceRestricciones.Muestras`). */
    private fun samples(points: List<P>, toleranceM: Double): List<Pair<P, P>> {
        val acc = cumulative(points)
        val length = acc.last()
        val margin = min(toleranceM / 3.0, 4.0)
        if (length <= 2 * margin) return listOf(pointAt(points, acc, length / 2))
        val step = max(1.0, toleranceM / 3.0)
        val result = ArrayList<Pair<P, P>>(ceil(length / step).toInt() + 1)
        var s = margin
        while (s < length - margin) {
            result += pointAt(points, acc, s)
            s += step
        }
        result += pointAt(points, acc, length - margin)
        return result
    }

    private fun pointAt(points: List<P>, acc: DoubleArray, s: Double): Pair<P, P> {
        if (points.size == 1) return points[0] to P(0.0, 0.0)
        for (i in 1 until points.size) {
            if (acc[i] < s && i < points.size - 1) continue
            val piece = acc[i] - acc[i - 1]
            val f = if (piece <= 0) 0.0 else ((s - acc[i - 1]) / piece).coerceIn(0.0, 1.0)
            val direction = P(points[i].x - points[i - 1].x, points[i].y - points[i - 1].y)
            return P(points[i - 1].x + f * direction.x, points[i - 1].y + f * direction.y) to direction
        }
        return points.last() to P(0.0, 0.0)
    }

    /** UTM zona 20 sur (WGS 84), Krüger de 4.º orden: la misma proyección que `Utm20S` de la API. */
    internal object Utm20S {
        private const val A = 6378137.0
        private const val F = 1 / 298.257223563
        private const val K0 = 0.9996
        private const val FALSE_EASTING = 500000.0
        private const val FALSE_NORTHING = 10000000.0
        private val LAMBDA0 = Math.toRadians(-63.0)
        private val N = F / (2 - F)
        private val RECTIFYING = A / (1 + N) * (1 + N * N / 4 + N.pow(4) / 64)
        private val ALPHA = doubleArrayOf(
            N / 2 - 2 * N * N / 3 + 5 * N.pow(3) / 16 + 41 * N.pow(4) / 180,
            13 * N * N / 48 - 3 * N.pow(3) / 5 + 557 * N.pow(4) / 1440,
            61 * N.pow(3) / 240 - 103 * N.pow(4) / 140,
            49561 * N.pow(4) / 161280,
        )
        private val E2N = 2 * sqrt(N) / (1 + N)

        fun project(p: LatLon): P {
            val phi = Math.toRadians(p.lat)
            val dl = Math.toRadians(p.lon) - LAMBDA0
            val sinPhi = sin(phi)
            val t = sinh(atanh(sinPhi) - E2N * atanh(E2N * sinPhi))
            val xi = atan2(t, cos(dl))
            val eta = atanh(sin(dl) / sqrt(1 + t * t))
            var x = eta
            var y = xi
            for (j in 1..4) {
                x += ALPHA[j - 1] * cos(2 * j * xi) * sinh(2 * j * eta)
                y += ALPHA[j - 1] * sin(2 * j * xi) * cosh(2 * j * eta)
            }
            return P(FALSE_EASTING + K0 * RECTIFYING * x, FALSE_NORTHING + K0 * RECTIFYING * y)
        }
    }
}
