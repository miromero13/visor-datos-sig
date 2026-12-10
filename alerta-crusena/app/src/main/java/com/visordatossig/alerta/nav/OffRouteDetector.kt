package com.visordatossig.alerta.nav

import kotlin.math.abs

/**
 * Fuera de ruta (S26): más de [thresholdM] de la línea durante [holdMs], o rumbo opuesto al de la ruta (contramano,
 * más de 135°) en movimiento durante [holdMs].
 */
class OffRouteDetector(val thresholdM: Double = 40.0, val holdMs: Long = 8_000) {
    private var awaySince: Long? = null
    private var wrongWaySince: Long? = null

    fun update(offsetM: Double, courseDiffDeg: Double?, speedMps: Double?, nowMs: Long): Boolean {
        awaySince = if (offsetM > thresholdM) awaySince ?: nowMs else null
        val wrongWay = courseDiffDeg != null && speedMps != null && speedMps >= Course.MIN_SPEED_MPS && abs(courseDiffDeg) > WRONG_WAY_DEG
        wrongWaySince = if (wrongWay) wrongWaySince ?: nowMs else null
        return listOfNotNull(awaySince, wrongWaySince).any { nowMs - it >= holdMs }
    }

    fun reset() {
        awaySince = null
        wrongWaySince = null
    }

    companion object {
        const val WRONG_WAY_DEG = 135.0
    }
}

/**
 * Límites de pedidos de ruta (S26): uno cada [minIntervalMs] en el chequeo en vivo; fuera de ruta o ante un incidente
 * nuevo en la ruta, uno cada [offRouteMinIntervalMs]. Un 429 hace esperar [baseBackoffMs], 2×, 4×… hasta
 * [maxBackoffMs], sin importar el motivo.
 */
class ReroutePolicy(
    val minIntervalMs: Long = 15_000,
    val offRouteMinIntervalMs: Long = 10_000,
    val baseBackoffMs: Long = 30_000,
    val maxBackoffMs: Long = 300_000,
) {
    private var lastRequest: Long? = null
    private var blockedUntil: Long = Long.MIN_VALUE
    private var backoffMs: Long = 0

    fun canRequest(nowMs: Long, offRoute: Boolean): Boolean {
        if (nowMs < blockedUntil) return false
        val last = lastRequest ?: return true
        return nowMs - last >= if (offRoute) offRouteMinIntervalMs else minIntervalMs
    }

    /** En espera por un 429. */
    fun blocked(nowMs: Long): Boolean = nowMs < blockedUntil

    fun onRequest(nowMs: Long) {
        lastRequest = nowMs
    }

    fun onRateLimited(nowMs: Long) {
        backoffMs = if (backoffMs == 0L) baseBackoffMs else minOf(backoffMs * 2, maxBackoffMs)
        blockedUntil = nowMs + backoffMs
    }

    fun onSuccess() {
        backoffMs = 0
    }
}
