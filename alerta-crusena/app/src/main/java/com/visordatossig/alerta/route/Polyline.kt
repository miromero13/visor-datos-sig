package com.visordatossig.alerta.route

/** Un punto WGS 84. */
data class LatLon(val lat: Double, val lon: Double)

/** Polilínea codificada de Google/OSRM (`polyline` = 5 decimales, `polyline6` = 6). */
object Polyline {
    fun decode(encoded: String, precision: Int = 6): List<LatLon> {
        require(precision == 5 || precision == 6) { "precision debe ser 5 o 6" }
        val factor = if (precision == 6) 1e6 else 1e5
        val points = ArrayList<LatLon>()
        var index = 0
        var lat = 0L
        var lon = 0L
        while (index < encoded.length) {
            val (dLat, afterLat) = next(encoded, index)
            val (dLon, afterLon) = next(encoded, afterLat)
            index = afterLon
            lat += dLat
            lon += dLon
            points += LatLon(lat / factor, lon / factor)
        }
        return points
    }

    private fun next(encoded: String, start: Int): Pair<Long, Int> {
        var result = 0L
        var shift = 0
        var index = start
        while (true) {
            require(index < encoded.length) { "polilínea truncada" }
            val b = encoded[index++].code - 63
            result = result or ((b and 0x1f).toLong() shl shift)
            shift += 5
            if (b < 0x20) break
        }
        val value = if (result and 1L != 0L) (result shr 1).inv() else result shr 1
        return value to index
    }
}
