package com.visordatossig.alerta.nav

import com.visordatossig.alerta.map.PublicIncident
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

/** S26: fuera de ruta, límites de pedidos, cámara, incidentes en la ruta, cambio de ruta y avisos de voz. */
class DriveRulesTest {

    @Test
    fun offRouteNeedsMoreThan40MetresFor8Seconds() {
        val d = OffRouteDetector()
        assertFalse(d.update(45.0, null, 10.0, 0))
        assertFalse(d.update(45.0, null, 10.0, 7_999))
        assertTrue(d.update(45.0, null, 10.0, 8_000))
        // De vuelta en la ruta se reinicia.
        assertFalse(d.update(10.0, null, 10.0, 9_000))
        assertFalse(d.update(41.0, null, 10.0, 10_000))
        assertFalse(d.update(41.0, null, 10.0, 17_000))
        assertTrue(d.update(41.0, null, 10.0, 18_000))
        // 40 m exactos no cuentan.
        val edge = OffRouteDetector()
        assertFalse(edge.update(40.0, null, 10.0, 0))
        assertFalse(edge.update(40.0, null, 10.0, 20_000))
        d.reset()
        assertFalse(d.update(45.0, null, 10.0, 30_000))
    }

    @Test
    fun wrongDirectionWhileMovingAlsoCounts() {
        val d = OffRouteDetector()
        assertFalse(d.update(5.0, 170.0, 8.0, 0))
        assertTrue(d.update(5.0, -160.0, 8.0, 8_000))
        // Parado (o casi) el rumbo no dice nada.
        val stopped = OffRouteDetector()
        assertFalse(stopped.update(5.0, 170.0, 0.5, 0))
        assertFalse(stopped.update(5.0, 170.0, 0.5, 20_000))
        // Un giro normal (90°) no es contramano.
        val turning = OffRouteDetector()
        assertFalse(turning.update(5.0, 90.0, 8.0, 0))
        assertFalse(turning.update(5.0, 90.0, 8.0, 20_000))
    }

    @Test
    fun oneRouteRequestEvery15SecondsUnlessOffRoute() {
        val p = ReroutePolicy()
        assertTrue(p.canRequest(0, offRoute = false))
        p.onRequest(0)
        assertFalse(p.canRequest(14_999, offRoute = false))
        assertTrue(p.canRequest(15_000, offRoute = false))
        assertFalse(p.canRequest(9_999, offRoute = true))
        assertTrue(p.canRequest(10_000, offRoute = true))
    }

    @Test
    fun a429BacksOffAndDoublesUpTo5Minutes() {
        val p = ReroutePolicy()
        p.onRequest(0)
        p.onRateLimited(0)
        assertFalse(p.canRequest(29_999, offRoute = true))
        assertTrue(p.canRequest(30_000, offRoute = false))
        p.onRequest(30_000)
        p.onRateLimited(30_000)
        assertFalse(p.canRequest(89_999, offRoute = true))
        assertTrue(p.canRequest(90_000, offRoute = false))
        repeat(6) { p.onRateLimited(90_000) }
        assertFalse(p.canRequest(389_999, offRoute = true))
        assertTrue(p.canRequest(390_000, offRoute = true))
        p.onSuccess()
        p.onRequest(400_000)
        p.onRateLimited(400_000)
        assertTrue(p.canRequest(430_000, offRoute = false))
    }

    @Test
    fun cameraModesAndRecenter() {
        val s = CameraState()
        assertEquals(CameraMode.HeadingUp, s.mode)
        assertFalse(s.showRecenter)
        val panned = s.panned()
        assertTrue(panned.showRecenter)
        assertNull(NavCamera.target(panned, A, 90.0, 10.0))
        assertFalse(panned.recentered().showRecenter)
        val north = panned.toggled()
        assertEquals(CameraMode.NorthUp, north.mode)
        assertTrue(north.following)
        assertEquals(CameraMode.HeadingUp, north.toggled().mode)
        assertEquals("Centrado en navegación", CameraMode.HeadingUp.label)
        assertEquals("Fijo al norte", CameraMode.NorthUp.label)

        assertEquals(CameraTarget(A, 90.0, 45.0, 17.0), NavCamera.target(s, A, 90.0, 10.0))
        assertEquals(CameraTarget(A, 0.0, 0.0, 17.0), NavCamera.target(north, A, 90.0, 10.0))
        assertEquals(0.0, NavCamera.target(s, A, null, null)!!.bearing, 0.0)
    }

    @Test
    fun zoomDependsOnSpeed() {
        assertEquals(17.5, NavCamera.zoomFor(null), 0.0)
        assertEquals(17.5, NavCamera.zoomFor(4.0), 0.0)
        assertEquals(17.0, NavCamera.zoomFor(10.0), 0.0)
        assertEquals(16.0, NavCamera.zoomFor(15.0), 0.0)
        assertEquals(15.0, NavCamera.zoomFor(25.0), 0.0)
    }

    private fun incident(id: String, p: com.visordatossig.alerta.route.LatLon, tipo: String? = "Calle anegada") =
        PublicIncident(id, p.lat, p.lon, tipo, "agua", "Validado", null, null)

    @Test
    fun incidentsWithin50MetresAheadAreOnTheRoute() {
        val line = RouteLine(L)
        val hits = IncidentsOnRoute.match(
            listOf(
                incident("cerca", offset(B, 30.0, 100.0)),   // a 30 m de la calle B, 300 m de recorrido
                incident("lejos", offset(B, 51.0, 150.0)),   // a 51 m: fuera
                incident("atras", offset(A, 20.0, 10.0)),    // ya pasado
                incident("esquina", offset(B, 0.0, 0.0)),
            ),
            line,
            fromAlongM = 100.0,
        )
        assertEquals(listOf("esquina", "cerca"), hits.map { it.incident.id })
        assertEquals(100.0, hits[0].aheadM, 0.5)
        assertEquals(200.0, hits[1].aheadM, 0.5)
        assertEquals(30.0, hits[1].offsetM, 0.5)
        assertEquals(50.0, IncidentsOnRoute.MAX_OFFSET_M, 0.0)
    }

    @Test
    fun theBoxCoversTheRemainingRouteWithMargin() {
        val box = IncidentsOnRoute.bboxAround(L, padM = 100.0)!!
        assertEquals(A.lon - 100.0 / (NavFixtures.M_PER_DEG_LAT * kotlin.math.cos(Math.toRadians(A.lat))), box.minLon, 1e-5)
        assertEquals(A.lat - 100.0 / NavFixtures.M_PER_DEG_LAT, box.minLat, 1e-5)
        assertEquals(C.lat + 100.0 / NavFixtures.M_PER_DEG_LAT, box.maxLat, 1e-5)
        assertTrue(box.isValid)
        assertNull(IncidentsOnRoute.bboxAround(emptyList()))
    }

    private fun nav(points: List<com.visordatossig.alerta.route.LatLon>, motor: String, osrmUnavailable: Boolean = false, verified: Boolean = true) =
        NavRoute(RouteLine(points), emptyList(), null, motor, C, ManeuverSource.Geometry, osrmUnavailable, verified = verified)

    @Test
    fun switchWhenTheNewRouteAvoidsAnIncidentOrANewCut() {
        val current = RouteLine(L)
        val atCorner = IncidentsOnRoute.match(listOf(incident("esquina", B)), current, 0.0)
        // Desvío por el sudeste (lejos de la esquina B).
        val detour = listOf(A, offset(A, 0.0, 200.0), C)
        assertEquals(SwitchReason.AvoidsIncident, RouteSwitch.decide(current, 0.0, atCorner, nav(detour, "osrm")))
        // La alternativa también pasa por el incidente: no se cambia.
        assertNull(RouteSwitch.decide(current, 0.0, atCorner, nav(L, "grafo")))
        // Sin incidentes: la API evita un corte nuevo (motor grafo) con otra geometría.
        assertEquals(SwitchReason.NewRestriction, RouteSwitch.decide(current, 0.0, emptyList(), nav(detour, "grafo")))
        // La misma geometría (o OSRM sin cortes): se sigue igual.
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(L, "grafo")))
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(detour, "osrm")))
        // El grafo porque OSRM no respondió no es un corte nuevo.
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(detour, "grafo", osrmUnavailable = true)))
        assertTrue(RouteSwitch.diverges(current, RouteLine(detour)))
        assertFalse(RouteSwitch.diverges(current, RouteLine(listOf(offset(A, 50.0, 0.0), B, C))))
    }

    /** S32: solo se cambia a una ruta revisada contra los bloqueos; un desvío corto alrededor de un bloqueo sí se toma. */
    @Test
    fun onlyCheckedRoutesAreAdoptedAndAShortDetourAroundABlockIsTaken() {
        val current = RouteLine(L)
        // Rodea 60 m de la calle A por una paralela a 45 m (menos de los 100 m de «camino distinto»).
        val around = listOf(A, offset(A, 70.0, 0.0), offset(A, 70.0, 45.0), offset(A, 130.0, 45.0), offset(A, 130.0, 0.0), B, C)
        assertFalse(RouteSwitch.diverges(current, RouteLine(around)))

        // La copia muestra que la ruta actual pasa por una calle bloqueada: se toma el desvío.
        assertEquals(SwitchReason.AvoidsBlock, RouteSwitch.decide(current, 0.0, emptyList(), nav(around, "grafo"), currentBlocked = true))
        // Incidente confirmado en el bloqueo, a 45 m del desvío: el desvío del grafo de la API también se toma.
        val hits = IncidentsOnRoute.match(listOf(incident("corte", offset(A, 100.0, 0.0))), current, 0.0)
        assertEquals(SwitchReason.NewRestriction, RouteSwitch.decide(current, 0.0, hits, nav(around, "grafo")))
        // Sin ninguna de las dos señales, una diferencia corta no es otra ruta.
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(around, "grafo")))
        // La misma línea con la ruta bloqueada: no hay a qué cambiar.
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(L, "grafo"), currentBlocked = true))

        // Una ruta sin revisar nunca se adopta, aunque evite el incidente o el bloqueo.
        assertNull(RouteSwitch.decide(current, 0.0, emptyList(), nav(around, "grafo", verified = false), currentBlocked = true))
        val atCorner = IncidentsOnRoute.match(listOf(incident("esquina", B)), current, 0.0)
        assertNull(RouteSwitch.decide(current, 0.0, atCorner, nav(listOf(A, offset(A, 0.0, 200.0), C), "osrm", verified = false)))
    }

    @Test
    fun spokenGuidanceAtThreeMomentsPerManeuver() {
        val right = Maneuver(ManeuverType.Turn, Direction.Right, B, "Calle B", 200.0)
        val a = Announcements()
        assertNull(a.update(right, 600.0, 10.0))
        assertEquals("En 300 metros, girá a la derecha por Calle B", a.update(right, 290.0, 10.0))
        assertNull(a.update(right, 280.0, 10.0))
        assertEquals("En 100 metros, girá a la derecha por Calle B", a.update(right, 95.0, 10.0))
        assertNull(a.update(right, 60.0, 10.0))
        assertEquals("Girá a la derecha por Calle B", a.update(right, 20.0, 10.0))
        assertNull(a.update(right, 10.0, 10.0))

        // En ruta rápida (más de 60 km/h) se avisa desde 800 m.
        val fast = Announcements()
        assertEquals("En 800 metros, girá a la derecha por Calle B", fast.update(right, 790.0, 20.0))

        // Una maniobra que aparece ya cerca se avisa una sola vez con su distancia.
        val late = Announcements()
        assertEquals("En 60 metros, girá a la derecha por Calle B", late.update(right, 60.0, 10.0))
        assertEquals("Girá a la derecha por Calle B", late.update(right, 25.0, 10.0))

        // La llegada no se dice como maniobra (la dice «Llegaste a destino»).
        val arrive = Maneuver(ManeuverType.Arrive, null, C, "Calle B", 400.0)
        val end = Announcements()
        assertEquals("En 100 metros, llegás a tu destino", end.update(arrive, 100.0, 10.0))
        assertNull(end.update(arrive, 20.0, 10.0))
        assertNull(end.update(null, null, 10.0))
    }
}
