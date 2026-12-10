package com.visordatossig.alerta.nav

import com.visordatossig.alerta.route.LatLon

/** Tipos de maniobra de OSRM (`maneuver.type`) agrupados como los dice la app. */
enum class ManeuverType { Depart, Turn, NewName, Continue, Merge, OnRamp, OffRamp, Fork, EndOfRoad, Roundabout, ExitRoundabout, Arrive, Notification }

/** Modificadores de OSRM (`maneuver.modifier`). */
enum class Direction { Straight, SlightLeft, Left, SharpLeft, SlightRight, Right, SharpRight, UTurn }

/** De dónde salen las maniobras de una ruta. */
enum class ManeuverSource {
    /** OSRM con `steps=true` sobre la misma geometría. */
    Osrm,
    /** OSRM con puntos de paso tomados de la geometría que devolvió la API (desvío por un corte). */
    OsrmVia,
    /** Giros de más de 35° de la geometría (sin nombres de calles). */
    Geometry,
}

/**
 * Una maniobra sobre la ruta. [street]: calle por la que se sigue después (null si no se conoce); [alongM]: metros desde
 * el inicio de la línea hasta la maniobra; [exit]: salida de la rotonda.
 */
data class Maneuver(
    val type: ManeuverType,
    val direction: Direction?,
    val location: LatLon,
    val street: String?,
    val alongM: Double,
    val exit: Int? = null,
)

object ManeuverMapping {
    fun type(osrm: String?): ManeuverType = when (osrm) {
        "depart" -> ManeuverType.Depart
        "arrive" -> ManeuverType.Arrive
        "turn", "roundabout turn" -> ManeuverType.Turn
        "new name" -> ManeuverType.NewName
        "continue", "use lane" -> ManeuverType.Continue
        "merge" -> ManeuverType.Merge
        "on ramp" -> ManeuverType.OnRamp
        "off ramp" -> ManeuverType.OffRamp
        "fork" -> ManeuverType.Fork
        "end of road" -> ManeuverType.EndOfRoad
        "roundabout", "rotary" -> ManeuverType.Roundabout
        "exit roundabout", "exit rotary" -> ManeuverType.ExitRoundabout
        "notification" -> ManeuverType.Notification
        else -> ManeuverType.Turn
    }

    fun direction(modifier: String?): Direction? = when (modifier) {
        "straight" -> Direction.Straight
        "slight left" -> Direction.SlightLeft
        "left" -> Direction.Left
        "sharp left" -> Direction.SharpLeft
        "slight right" -> Direction.SlightRight
        "right" -> Direction.Right
        "sharp right" -> Direction.SharpRight
        "uturn" -> Direction.UTurn
        else -> null
    }

    /** Dirección según el giro en grados (positivo = derecha); null por debajo de [GeometryManeuvers.TURN_DEG]. */
    fun direction(turnDeg: Double): Direction? {
        val a = kotlin.math.abs(turnDeg)
        val right = turnDeg > 0
        return when {
            a <= GeometryManeuvers.TURN_DEG -> null
            a <= 60.0 -> if (right) Direction.SlightRight else Direction.SlightLeft
            a <= 135.0 -> if (right) Direction.Right else Direction.Left
            a <= 170.0 -> if (right) Direction.SharpRight else Direction.SharpLeft
            else -> Direction.UTurn
        }
    }
}
