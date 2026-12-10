package com.visordatossig.alerta.nav

import com.visordatossig.alerta.route.LatLon
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** La ruta que se está manejando: línea, maniobras, duración estimada de toda la línea y destino. */
data class NavRoute(
    val line: RouteLine,
    val maneuvers: List<Maneuver>,
    val durationS: Double?,
    val motor: String,
    val destination: LatLon,
    val source: ManeuverSource,
    val osrmUnavailable: Boolean = false,
    val withoutIncidentCoverage: Boolean = false,
    val coverageWarning: String? = null,
    /** S32: la ruta pasó la garantía de no cruzar bloqueos ([com.visordatossig.alerta.route.RouteOutcome.Found.verified]). */
    val verified: Boolean = true,
)

/**
 * Dónde va el vehículo sobre la ruta: [next] es la próxima maniobra a indicar (sin la salida, las salidas de rotonda ni
 * los avisos), [then] la siguiente, [street] la calle por la que va y [arrived] la llegada (a menos de 30 m).
 */
data class Progress(
    val alongM: Double,
    val offsetM: Double,
    val bearingDeg: Double,
    val remainingM: Double,
    val remainingS: Double,
    val next: Maneuver?,
    val distanceToNextM: Double?,
    val then: Maneuver?,
    val street: String?,
    val arrived: Boolean,
)

object RouteProgress {
    const val ARRIVAL_M = 30.0
    /** Sin duración de la ruta se estima a 30 km/h. */
    const val DEFAULT_SPEED_MPS = 30_000.0 / 3600.0
    /** Una maniobra a menos de esto por detrás de la posición ya se hizo. */
    private const val PASSED_M = 5.0

    private val SANTA_CRUZ: ZoneId = ZoneId.of("America/La_Paz")
    private val CLOCK = DateTimeFormatter.ofPattern("HH:mm", Locale.ROOT)
    private val SILENT = setOf(ManeuverType.Depart, ManeuverType.ExitRoundabout, ManeuverType.Notification)

    fun of(route: NavRoute, position: LatLon, hintAlongM: Double? = null): Progress {
        val line = route.line
        val snap = line.snap(position, hintAlongM)
        val length = line.lengthM
        val remaining = (length - snap.alongM).coerceAtLeast(0.0)
        val remainingS = route.durationS?.takeIf { it.isFinite() && it >= 0 && length > 0 }?.let { it * remaining / length }
            ?: remaining / DEFAULT_SPEED_MPS
        val upcoming = route.maneuvers.filter { it.type !in SILENT && it.alongM > snap.alongM + PASSED_M }
        val next = upcoming.firstOrNull()
        val street = route.maneuvers.lastOrNull { it.alongM <= snap.alongM + PASSED_M && !it.street.isNullOrBlank() && it.type != ManeuverType.Arrive }?.street
        val arrived = Geo.distanceM(position, route.destination) < ARRIVAL_M ||
            (snap.offsetM < ARRIVAL_M && remaining < ARRIVAL_M)
        return Progress(
            alongM = snap.alongM,
            offsetM = snap.offsetM,
            bearingDeg = snap.bearingDeg,
            remainingM = remaining,
            remainingS = remainingS,
            next = next,
            distanceToNextM = next?.let { it.alongM - snap.alongM },
            then = upcoming.getOrNull(1),
            street = street,
            arrived = arrived,
        )
    }

    /** Hora de llegada en Santa Cruz al minuto más cercano («15:10»). */
    fun eta(nowMs: Long, remainingS: Double): String {
        val at = nowMs + (remainingS.coerceAtLeast(0.0) * 1000).toLong() + 30_000
        return CLOCK.format(Instant.ofEpochMilli(at - Math.floorMod(at, 60_000L)).atZone(SANTA_CRUZ))
    }
}
