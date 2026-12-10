package com.visordatossig.alerta.nav

import com.visordatossig.alerta.route.LatLon

/** Una posición del GPS durante el viaje. [speedMps] y [bearingDeg] solo si el teléfono los informa. */
data class Fix(
    val point: LatLon,
    val timeMs: Long,
    val speedMps: Double? = null,
    val bearingDeg: Double? = null,
    val accuracyM: Double? = null,
)

/** Rumbo del vehículo para la cámara «Centrado en navegación» y la detección de contramano. */
object Course {
    /** Con menos velocidad que esta el rumbo del GPS no es confiable. */
    const val MIN_SPEED_MPS = 1.5
    /** Desplazamiento mínimo entre dos posiciones para calcular el rumbo. */
    const val MIN_MOVE_M = 5.0

    fun of(fix: Fix, previous: Fix?, fallback: Double?): Double? {
        val speed = fix.speedMps
        val gps = fix.bearingDeg
        if (gps != null && speed != null && speed >= MIN_SPEED_MPS) return gps
        if (previous != null && Geo.distanceM(previous.point, fix.point) >= MIN_MOVE_M) return Geo.bearingDeg(previous.point, fix.point)
        return fallback
    }
}
