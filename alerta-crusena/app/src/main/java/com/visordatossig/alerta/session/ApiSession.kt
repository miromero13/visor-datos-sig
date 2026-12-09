package com.visordatossig.alerta.session

import com.visordatossig.alerta.network.Cuenta
import kotlinx.serialization.Serializable
import java.time.Clock
import java.time.Duration
import java.time.Instant
import java.time.OffsetDateTime

/** Sesión emitida por la API (Bearer en Android) y la última copia de la cuenta, para arrancar sin red. */
@Serializable
data class ApiSession(
    val accessToken: String,
    val refreshToken: String,
    val expiresAt: String? = null,
    val cuenta: Cuenta? = null,
) {
    fun expiresAtInstant(): Instant? = expiresAt?.let { runCatching { OffsetDateTime.parse(it).toInstant() }.getOrNull() }

    /** True cuando el token de acceso vence dentro de [margin]; sin fecha conocida se confía en el 401. */
    fun expiresWithin(clock: Clock, margin: Duration): Boolean =
        expiresAtInstant()?.let { !Instant.now(clock).plus(margin).isBefore(it) } ?: false
}
