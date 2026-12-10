package com.visordatossig.alerta.nav

import java.util.Locale
import kotlin.math.roundToLong

/** Indicaciones de la navegación en voseo cruceño (S26). */
object Instructions {
    const val ARRIVED = "Llegaste a destino"
    const val REROUTE_CUT = "Recalculando: hay un corte confirmado en tu ruta"
    const val REROUTE = "Recalculando la ruta"
    const val OFFLINE = "Sin conexión: sin datos en vivo"
    const val NO_COVERAGE = "Sin cobertura de incidentes: ruta sin aviso de cortes"
    const val NO_ROUTE = "No hay una ruta segura desde acá ahora. Seguimos con la última ruta."

    /** Desde acá se habla en km (975 m ya se redondea a «1 km»). */
    private const val KM_FROM = 975.0

    private val ORDINALES = listOf("primera", "segunda", "tercera", "cuarta", "quinta", "sexta", "séptima", "octava")

    /** «Girá a la derecha por Av. Cañoto». */
    fun text(m: Maneuver): String = phrase(m).replaceFirstChar { it.uppercase(Locale.ROOT) }

    /** «En 200 m, girá a la derecha por Av. Cañoto». */
    fun cue(distanceM: Double, m: Maneuver): String = "En ${distance(distanceM)}, ${phrase(m)}"

    /** Para la voz: «En 200 metros, girá a la derecha por Av. Cañoto». */
    fun spokenCue(distanceM: Double, m: Maneuver): String = "En ${spokenDistance(distanceM)}, ${phrase(m)}"

    fun spokenText(m: Maneuver): String = text(m)

    /** «Después: girá a la izquierda». */
    fun then(m: Maneuver): String = "Después: ${phrase(m)}"

    /** Distancia de guía redondeada: de 10 en 10 m hasta 100 m, de 50 en 50 m hasta 1 km y después en km con un decimal. */
    fun distance(m: Double): String {
        val r = rounded(m)
        return if (r < KM_FROM) "${r.toLong()} m" else "${km(r)} km"
    }

    fun spokenDistance(m: Double): String {
        val r = rounded(m)
        if (r < KM_FROM) return "${r.toLong()} metros"
        val k = km(r)
        return if (k == "1") "1 kilómetro" else "$k kilómetros"
    }

    /** «Incidente confirmado en tu ruta: Calle anegada, a 350 m». */
    fun incidentBanner(tipo: String?, aheadM: Double): String {
        val what = tipo?.trim()?.takeIf { it.isNotEmpty() }?.let { ": $it" } ?: ""
        return "Incidente confirmado en tu ruta$what, a ${distance(aheadM)}"
    }

    private fun rounded(m: Double): Double {
        val v = if (m.isFinite()) maxOf(0.0, m) else 0.0
        return when {
            v < 95.0 -> maxOf(10.0, (v / 10.0).roundToLong() * 10.0)
            v < KM_FROM -> (v / 50.0).roundToLong() * 50.0
            else -> v
        }
    }

    private fun km(m: Double): String {
        val tenths = (m / 100.0).roundToLong()
        return if (tenths % 10 == 0L) "${tenths / 10}" else "${tenths / 10},${tenths % 10}"
    }

    private fun side(d: Direction?): String? = when (d) {
        Direction.Left, Direction.SlightLeft, Direction.SharpLeft -> "a la izquierda"
        Direction.Right, Direction.SlightRight, Direction.SharpRight -> "a la derecha"
        else -> null
    }

    private fun turn(d: Direction?): String = when (d) {
        Direction.Left -> "girá a la izquierda"
        Direction.Right -> "girá a la derecha"
        Direction.SlightLeft -> "girá levemente a la izquierda"
        Direction.SlightRight -> "girá levemente a la derecha"
        Direction.SharpLeft -> "girá cerrado a la izquierda"
        Direction.SharpRight -> "girá cerrado a la derecha"
        Direction.UTurn -> "hacé un giro en U"
        Direction.Straight, null -> "seguí derecho"
    }

    private fun por(street: String?): String = street?.trim()?.takeIf { it.isNotEmpty() }?.let { " por $it" } ?: ""

    private fun hacia(street: String?): String = street?.trim()?.takeIf { it.isNotEmpty() }?.let { " hacia $it" } ?: ""

    /** La indicación en minúscula inicial, para usarla sola o después de «En 200 m, ». */
    private fun phrase(m: Maneuver): String = when (m.type) {
        ManeuverType.Depart -> "arrancá" + por(m.street)
        ManeuverType.Arrive -> "llegás a tu destino" + (side(m.direction)?.let { " $it" } ?: "")
        ManeuverType.NewName -> if (m.street.isNullOrBlank()) "seguí derecho" else "seguí" + por(m.street)
        ManeuverType.Continue, ManeuverType.Turn, ManeuverType.Notification -> turn(m.direction) + por(m.street)
        ManeuverType.EndOfRoad -> "al final de la calle, " + turn(m.direction) + por(m.street)
        ManeuverType.Fork -> "en la bifurcación, mantenete " + (side(m.direction) ?: "derecho") + por(m.street)
        ManeuverType.Merge -> "incorporate a " + (m.street?.trim()?.takeIf { it.isNotEmpty() } ?: "la vía")
        ManeuverType.OnRamp -> "tomá la rampa" + (side(m.direction)?.let { " $it" } ?: "") + hacia(m.street)
        ManeuverType.OffRamp -> "tomá la salida" + (side(m.direction)?.let { " $it" } ?: "") + hacia(m.street)
        ManeuverType.Roundabout -> {
            val exit = m.exit
            when {
                exit == null || exit < 1 -> "entrá a la rotonda"
                exit <= ORDINALES.size -> "en la rotonda, tomá la ${ORDINALES[exit - 1]} salida" + hacia(m.street)
                else -> "en la rotonda, tomá la salida $exit" + hacia(m.street)
            }
        }
        ManeuverType.ExitRoundabout -> "salí de la rotonda" + por(m.street)
    }
}
