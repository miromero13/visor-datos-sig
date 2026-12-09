package com.visordatossig.alerta.offline

import java.time.Instant
import java.time.OffsetDateTime

/**
 * Restricción lista para el motor, con la misma traducción que la API (`RestriccionTramo.ParaMotor`): horas en segundos
 * Unix, `hasta` null = sin fin (`Long.MAX_VALUE`), penalización sin factor = 1000 (sin efecto).
 */
data class RestrictionSpec(val segmentId: Long, val bloqueo: Boolean, val factorPermille: UInt, val desde: Long, val hasta: Long)

/** Null si la restricción no se puede leer (tipo desconocido, fecha inválida o factor fuera de rango). */
fun RestriccionVigente.toSpec(): RestrictionSpec? {
    val desde = parseInstant(desde)?.epochSecond ?: return null
    val hasta = if (hasta == null) Long.MAX_VALUE else parseInstant(hasta)?.epochSecond ?: return null
    return when (tipo) {
        "Bloqueo" -> RestrictionSpec(idTramo, true, 0u, desde, hasta)
        "Penalizacion" -> {
            val f = factor ?: 1000L
            if (f < 1000L || f > UInt.MAX_VALUE.toLong()) null else RestrictionSpec(idTramo, false, f.toUInt(), desde, hasta)
        }
        else -> null
    }
}

/** ISO 8601 con desplazamiento (`DateTimeOffset` de la API) o con `Z`. */
fun parseInstant(iso: String?): Instant? = iso?.let { runCatching { OffsetDateTime.parse(it).toInstant() }.getOrNull() }
