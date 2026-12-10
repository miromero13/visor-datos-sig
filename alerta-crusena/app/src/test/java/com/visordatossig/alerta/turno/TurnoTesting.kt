package com.visordatossig.alerta.turno

import com.visordatossig.alerta.network.PosicionCuadrillaRequest
import kotlinx.coroutines.test.TestCoroutineScheduler
import java.time.Clock
import java.time.Instant
import java.time.ZoneId
import java.time.ZoneOffset

/** Solo pruebas: reloj que avanza con el tiempo virtual de las corrutinas (zona de Santa Cruz, −04:00). */
class VirtualClock(
    private val scheduler: TestCoroutineScheduler,
    private val base: Instant = Instant.parse("2026-12-10T14:30:00Z"),
    private val zoneId: ZoneId = ZoneOffset.ofHours(-4),
) : Clock() {
    override fun getZone(): ZoneId = zoneId
    override fun withZone(zone: ZoneId): Clock = VirtualClock(scheduler, base, zone)
    override fun instant(): Instant = base.plusMillis(scheduler.currentTime)
}

/** Solo pruebas: envíos registrados con su hora y respuestas programadas (la última se repite). */
class FakePosicionSender(private val clock: Clock) : PosicionSender {
    data class Envio(val en: Instant, val body: PosicionCuadrillaRequest)

    val envios = mutableListOf<Envio>()
    private val respuestas = ArrayDeque<EnvioPosicion>()

    fun responder(vararg r: EnvioPosicion) {
        respuestas.addAll(r)
    }

    /** Desde ahora responde siempre [r] (por ejemplo, vuelve la red). */
    fun siempre(r: EnvioPosicion) {
        respuestas.clear()
        respuestas.add(r)
    }

    override suspend fun enviar(body: PosicionCuadrillaRequest): EnvioPosicion {
        envios += Envio(clock.instant(), body)
        return if (respuestas.size > 1) respuestas.removeFirst() else respuestas.firstOrNull() ?: EnvioPosicion.Ok
    }
}

/** Solo pruebas: servicio en primer plano que cuenta arranques y paradas. */
class FakeTurnoServicio : TurnoServicio {
    var iniciadas = 0
    var detenidas = 0
    override fun iniciar() { iniciadas++ }
    override fun detener() { detenidas++ }
}
