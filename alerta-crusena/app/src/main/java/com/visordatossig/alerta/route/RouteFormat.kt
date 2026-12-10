package com.visordatossig.alerta.route

import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt

/** Textos de la ruta segura (voseo, formato de Bolivia). */
object RouteFormat {
    private val SANTA_CRUZ: ZoneId = ZoneId.of("America/La_Paz")
    private val DATE = DateTimeFormatter.ofPattern("dd/MM/yyyy", Locale.ROOT)
    private val DATE_TIME = DateTimeFormatter.ofPattern("dd/MM/yyyy HH:mm", Locale.ROOT)

    /** «Red vial de OpenStreetMap del 07/12/2026» (la fecha de la instantánea del grafo, en hora de Santa Cruz). */
    fun snapshot(iso: String?): String? = parse(iso)?.let { "Red vial de OpenStreetMap del ${DATE.format(it.atZoneSameInstant(SANTA_CRUZ))}" }

    /** Fecha y hora de Santa Cruz para listas («09/12/2026 11:00»). */
    fun dateTime(iso: String?): String? = parse(iso)?.let { DATE_TIME.format(it.atZoneSameInstant(SANTA_CRUZ)) }

    /** «Restricciones al 09/12/2026 11:00»: hora de la copia sin conexión de restricciones, en hora de Santa Cruz. */
    fun restrictionsAt(iso: String?): String? = dateTime(iso)?.let { "Restricciones al $it" }

    /** «9,9 km · 14 min» (o «850 m · 2 min»). */
    fun summary(distanceM: Double?, durationS: Double?): String? =
        listOfNotNull(distance(distanceM), duration(durationS)).takeIf { it.isNotEmpty() }?.joinToString(" · ")

    /** «850 m» o «9,9 km»; null sin un valor válido. */
    fun distance(distanceM: Double?): String? = distanceM?.takeIf { it.isFinite() && it >= 0 }?.let { d ->
        if (d < 1000) "${d.roundToInt()} m" else String.format(Locale.ROOT, "%.1f km", d / 1000).replace('.', ',')
    }

    /** «14 min» (al menos 1); null sin un valor válido. */
    fun duration(durationS: Double?): String? =
        durationS?.takeIf { it.isFinite() && it >= 0 }?.let { s -> "${maxOf(1, (s / 60).roundToInt())} min" }

    /** Qué motor atendió la ruta (plan §5.2). */
    fun motor(motor: String, withoutIncidentCoverage: Boolean = false, partialCoverage: Boolean = false): String = when {
        partialCoverage -> "Ruta combinada: Alerta Cruceña dentro de Santa Cruz y OSRM afuera."
        withoutIncidentCoverage && motor == "osrm" -> "Ruta calculada por OSRM (sin verificación de incidentes)."
        motor == "osrm" -> "Ruta habitual: no pasa por ningún tramo afectado."
        motor == "grafo" -> "Ruta que evita los tramos afectados, calculada por Alerta Cruceña."
        else -> motor
    }

    private fun parse(iso: String?): OffsetDateTime? = iso?.let { runCatching { OffsetDateTime.parse(it) }.getOrNull() }
}
