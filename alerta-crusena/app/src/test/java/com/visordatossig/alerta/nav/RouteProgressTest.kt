package com.visordatossig.alerta.nav

import com.visordatossig.alerta.nav.NavFixtures.A
import com.visordatossig.alerta.nav.NavFixtures.B
import com.visordatossig.alerta.nav.NavFixtures.C
import com.visordatossig.alerta.nav.NavFixtures.L
import com.visordatossig.alerta.nav.NavFixtures.offset
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant

/** S26: próxima maniobra, la siguiente, calle actual, lo que falta, hora de llegada y llegada (< 30 m). */
class RouteProgressTest {
    private val line = RouteLine(L)
    private val route = NavRoute(line, NavFixtures.lManeuvers(line), durationS = 80.0, motor = "osrm", destination = C, source = ManeuverSource.Osrm)

    @Test
    fun nextManeuverThenAndRemaining() {
        val p = RouteProgress.of(route, offset(A, 50.0, 4.0))
        assertEquals(50.0, p.alongM, 0.5)
        assertEquals(4.0, p.offsetM, 0.5)
        assertEquals(ManeuverType.Turn, p.next!!.type)
        assertEquals(150.0, p.distanceToNextM!!, 0.5)
        assertEquals(ManeuverType.Arrive, p.then!!.type)
        assertEquals("Calle A", p.street)
        assertEquals(350.0, p.remainingM, 1.0)
        // Tiempo restante proporcional a la duración de la ruta (80 s para 400 m).
        assertEquals(70.0, p.remainingS, 0.5)
        assertFalse(p.arrived)
    }

    @Test
    fun afterTheTurnTheStreetChangesAndTheArrivalIsNext() {
        val p = RouteProgress.of(route, offset(B, 0.0, 60.0))
        assertEquals(ManeuverType.Arrive, p.next!!.type)
        assertEquals(140.0, p.distanceToNextM!!, 0.5)
        assertNull(p.then)
        assertEquals("Calle B", p.street)
        assertEquals(90.0, p.bearingDeg, 0.5)
    }

    @Test
    fun arrivalBelow30Metres() {
        assertFalse(RouteProgress.of(route, offset(C, 0.0, -31.0)).arrived)
        val near = RouteProgress.of(route, offset(C, 0.0, -29.0))
        assertTrue(near.arrived)
        // Cerca del destino aunque la línea termine un poco antes.
        assertTrue(RouteProgress.of(route, offset(C, 20.0, 0.0)).arrived)
    }

    @Test
    fun withoutDurationTheTimeUses30KmPerHour() {
        val p = RouteProgress.of(route.copy(durationS = null), A)
        assertEquals(400.0 / (30_000.0 / 3600.0), p.remainingS, 1.0)
    }

    @Test
    fun etaIsTheClockInSantaCruz() {
        val now = Instant.parse("2026-12-09T18:00:00Z").toEpochMilli() // 14:00 en Santa Cruz (UTC-4)
        assertEquals("15:10", RouteProgress.eta(now, 70.0 * 60))
        assertEquals("14:01", RouteProgress.eta(now, 59.0))
    }
}
