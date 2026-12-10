package com.visordatossig.alerta.nav

import com.visordatossig.alerta.nav.NavFixtures.A
import com.visordatossig.alerta.nav.NavFixtures.B
import com.visordatossig.alerta.nav.NavFixtures.C
import com.visordatossig.alerta.nav.NavFixtures.L
import com.visordatossig.alerta.nav.NavFixtures.offset
import org.junit.Assert.assertEquals
import org.junit.Test

/** S26: avance sobre la polilínea (proyección, distancia recorrida y lo que falta). */
class GeoTest {
    @Test
    fun distanceAndBearing() {
        assertEquals(200.0, Geo.distanceM(A, B), 0.5)
        assertEquals(0.0, Geo.bearingDeg(A, B), 0.5)
        assertEquals(90.0, Geo.bearingDeg(B, C), 0.5)
        assertEquals(270.0, Geo.bearingDeg(C, B), 0.5)
        assertEquals(90.0, Geo.turnDeg(0.0, 90.0), 1e-9)
        assertEquals(-90.0, Geo.turnDeg(0.0, 270.0), 1e-9)
        assertEquals(-20.0, Geo.turnDeg(10.0, 350.0), 1e-9)
        assertEquals(180.0, Geo.turnDeg(0.0, 180.0), 1e-9)
    }

    @Test
    fun snapProjectsOntoTheNearestSegment() {
        val line = RouteLine(L)
        assertEquals(400.0, line.lengthM, 1.0)

        val snap = line.snap(offset(A, 100.0, 10.0))
        assertEquals(0, snap.segment)
        assertEquals(100.0, snap.alongM, 0.5)
        assertEquals(10.0, snap.offsetM, 0.5)
        assertEquals(0.0, snap.bearingDeg, 0.5)

        val second = line.snap(offset(B, -30.0, 150.0))
        assertEquals(1, second.segment)
        assertEquals(350.0, second.alongM, 0.5)
        assertEquals(30.0, second.offsetM, 0.5)
        assertEquals(90.0, second.bearingDeg, 0.5)

        // Antes del inicio: se proyecta al primer punto.
        val before = line.snap(offset(A, -25.0, 0.0))
        assertEquals(0.0, before.alongM, 1e-6)
        assertEquals(25.0, before.offsetM, 0.5)
    }

    @Test
    fun theHintKeepsTheSnapOnTheStretchBeingDriven() {
        // Ruta que vuelve por la misma calle (ida y vuelta): con la pista se elige el tramo de vuelta.
        val line = RouteLine(listOf(A, B, A))
        val p = offset(A, 100.0, 3.0)
        assertEquals(100.0, line.snap(p).alongM, 0.5)
        assertEquals(300.0, line.snap(p, hintAlongM = 290.0).alongM, 0.5)
    }

    @Test
    fun pointAtSliceAndBearingAt() {
        val line = RouteLine(L)
        val p = line.pointAt(300.0)
        assertEquals(0.0, Geo.distanceM(p, offset(B, 0.0, 100.0)), 0.5)
        assertEquals(0.0, Geo.distanceM(line.pointAt(-5.0), A), 1e-6)
        assertEquals(0.0, Geo.distanceM(line.pointAt(10_000.0), C), 1e-6)
        assertEquals(90.0, line.bearingAt(250.0), 0.5)

        val rest = line.slice(100.0)
        assertEquals(3, rest.size)
        assertEquals(0.0, Geo.distanceM(rest[0], offset(A, 100.0, 0.0)), 0.5)
        assertEquals(B, rest[1])
        assertEquals(C, rest[2])

        val window = line.slice(100.0, 300.0)
        assertEquals(3, window.size)
        assertEquals(0.0, Geo.distanceM(window.last(), offset(B, 0.0, 100.0)), 0.5)
    }

    @Test
    fun courseUsesTheGpsBearingWhenMovingOtherwiseTheLastFixes() {
        val moving = Fix(B, 1_000, speedMps = 8.0, bearingDeg = 92.0)
        assertEquals(92.0, Course.of(moving, null, null)!!, 1e-9)
        // Parado: el rumbo del GPS no sirve; se usa el de las dos últimas posiciones (si se movió al menos 5 m).
        val slow = Fix(offset(B, 0.0, 20.0), 2_000, speedMps = 0.5, bearingDeg = 10.0)
        assertEquals(90.0, Course.of(slow, Fix(B, 1_000), null)!!, 0.5)
        // Sin movimiento: se mantiene el anterior.
        assertEquals(45.0, Course.of(Fix(B, 3_000, speedMps = 0.0), Fix(B, 2_000), 45.0)!!, 1e-9)
    }
}
