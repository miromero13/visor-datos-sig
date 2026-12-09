package com.visordatossig.alerta.route

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RouteFormatTest {

    @Test
    fun snapshotDateIsShownInSantaCruzTime() {
        assertEquals("Red vial de OpenStreetMap del 07/12/2026", RouteFormat.snapshot("2026-12-07T21:21:35+00:00"))
        // 02:00 UTC del 8 sigue siendo el 7 en Santa Cruz (UTC−4).
        assertEquals("Red vial de OpenStreetMap del 07/12/2026", RouteFormat.snapshot("2026-12-08T02:00:00Z"))
        assertNull(RouteFormat.snapshot(null))
        assertNull(RouteFormat.snapshot("ayer"))
    }

    @Test
    fun summaryUsesKilometresWithCommaAndWholeMinutes() {
        assertEquals("9,9 km · 14 min", RouteFormat.summary(9860.2, 855.1))
        assertEquals("850 m · 1 min", RouteFormat.summary(850.0, 20.0))
        assertEquals("1,0 km", RouteFormat.summary(1000.0, null))
        assertNull(RouteFormat.summary(null, null))
    }

    @Test
    fun dateTimeIsLocal() {
        assertEquals("09/12/2026 11:00", RouteFormat.dateTime("2026-12-09T15:00:00+00:00"))
    }

    @Test
    fun motorLabels() {
        assertEquals("Ruta habitual: no pasa por ningún tramo afectado.", RouteFormat.motor("osrm"))
        assertEquals("Ruta que evita los tramos afectados, calculada por Alerta Cruceña.", RouteFormat.motor("grafo"))
    }
}
