package com.visordatossig.alerta.nav

import com.visordatossig.alerta.route.LatLon

/** Los dos modos de cámara del viaje que elige la persona (S26). */
enum class CameraMode(val label: String) {
    /** Rumbo arriba, inclinada ~45° y zoom según la velocidad. */
    HeadingUp("Centrado en navegación"),
    /** Norte arriba, sin inclinación. */
    NorthUp("Fijo al norte"),
}

/** Modo y si la cámara sigue al vehículo; al mover el mapa con el dedo deja de seguirlo y aparece «Recentrar». */
data class CameraState(val mode: CameraMode = CameraMode.HeadingUp, val following: Boolean = true) {
    val showRecenter: Boolean get() = !following

    /** Cambiar de modo también vuelve a seguir al vehículo. */
    fun toggled(): CameraState =
        CameraState(if (mode == CameraMode.HeadingUp) CameraMode.NorthUp else CameraMode.HeadingUp, following = true)

    fun panned(): CameraState = copy(following = false)

    fun recentered(): CameraState = copy(following = true)
}

data class CameraTarget(val center: LatLon, val bearing: Double, val tilt: Double, val zoom: Double)

object NavCamera {
    const val TILT_DEG = 45.0

    /** Más rápido, más lejos: 17,5 hasta 15 km/h, 17 hasta 40, 16 hasta 70 y 15 por encima. */
    fun zoomFor(speedMps: Double?): Double {
        val kmh = (speedMps ?: 0.0) * 3.6
        return when {
            kmh <= 15.0 -> 17.5
            kmh <= 40.0 -> 17.0
            kmh <= 70.0 -> 16.0
            else -> 15.0
        }
    }

    /** Cámara para la posición; null cuando la persona movió el mapa (no se la pisa hasta «Recentrar»). */
    fun target(state: CameraState, position: LatLon, courseDeg: Double?, speedMps: Double?): CameraTarget? {
        if (!state.following) return null
        val zoom = zoomFor(speedMps)
        return when (state.mode) {
            CameraMode.HeadingUp -> CameraTarget(position, courseDeg ?: 0.0, TILT_DEG, zoom)
            CameraMode.NorthUp -> CameraTarget(position, 0.0, 0.0, zoom)
        }
    }
}
