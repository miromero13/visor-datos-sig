package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.nav.CameraMode
import com.visordatossig.alerta.nav.Fix
import com.visordatossig.alerta.nav.Instructions
import com.visordatossig.alerta.nav.ManeuverSource
import com.visordatossig.alerta.nav.NavFixtures
import com.visordatossig.alerta.nav.NavFixtures.A
import com.visordatossig.alerta.nav.NavFixtures.B
import com.visordatossig.alerta.nav.NavFixtures.C
import com.visordatossig.alerta.nav.NavFixtures.L
import com.visordatossig.alerta.nav.NavFixtures.offset
import com.visordatossig.alerta.nav.RouteLine
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import java.time.Clock
import java.time.Instant
import java.time.ZoneId
import java.time.ZoneOffset

/**
 * S26: viaje en auto. Pasos guiados, fuera de ruta → nueva ruta desde la posición, chequeo en vivo de incidentes
 * validados y de la ruta de la API (cambio automático por un corte), límites de pedidos (30 s, 429), sin conexión y
 * llegada. Reloj fijo: los tiempos los pone la prueba.
 */
class NavegacionViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private class TestClock(var ms: Long) : Clock() {
        override fun getZone(): ZoneId = ZoneOffset.UTC
        override fun withZone(zone: ZoneId?): Clock = this
        override fun instant(): Instant = Instant.ofEpochMilli(ms)
    }

    /** 14:00 en Santa Cruz. */
    private val t0 = Instant.parse("2026-12-09T18:00:00Z").toEpochMilli()
    private val clock = TestClock(t0)
    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(offline: OfflineRouteFallback = OfflineRouteFallback { _, _ -> null }): NavegacionViewModel {
        val retrofit = apiRetrofit(server.url("/").toString(), OkHttpClient())
        val incidentes = retrofit.create(IncidentesApi::class.java)
        return NavegacionViewModel(
            RouteRepository(retrofit.create(MapServerApi::class.java), incidentes),
            PublicIncidentsRepository(incidentes),
            offline,
            clock,
        )
    }

    private val casa = Place("lugar:1", "Casa", C.lat, C.lon)
    private val line = RouteLine(L)
    private val found = RouteOutcome.Found(
        L, "osrm", 400.0, 80.0, null, false,
        maneuvers = NavFixtures.lManeuvers(line), maneuverSource = ManeuverSource.Osrm,
    )

    private fun started(): NavegacionViewModel = viewModel().also { it.start(casa, found) }

    private fun grafo(points: List<LatLon>) = MockResponse().setBody(
        """{"data":{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":null,"ruta":{"geometria":{"type":"LineString",""" +
            """"coordinates":[${points.joinToString(",") { "[${it.lon},${it.lat}]" }}]},"distanciaM":420.0,"duracionS":90.0,"tramos":[]}},"meta":{}}"""
    )

    private fun incidentes(vararg points: LatLon) = MockResponse().setBody(
        """{"data":{"type":"FeatureCollection","features":[""" +
            points.mapIndexed { i, p ->
                """{"type":"Feature","id":"i-$i","geometry":{"type":"Point","coordinates":[${p.lon},${p.lat}]},""" +
                    """"properties":{"idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje","estado":"Validado"}}"""
            }.joinToString(",") + """]},"meta":{}}"""
    )

    private fun posts() = routes.requests.count { it.method == "POST" && it.path == "/api/rutas" }
    private fun incidentGets() = routes.requests.count { it.method == "GET" && it.path!!.startsWith("/api/public/incidentes") }
    private fun check(vm: NavegacionViewModel) = runBlocking { vm.checkNow().join() }

    @Test
    fun startingTheTripShowsTheNextManeuverEtaAndSpeaksIt() {
        val vm = started()
        val ui = vm.ui.value

        assertTrue(ui.active)
        assertEquals("Casa", ui.destination!!.label)
        assertEquals(L, ui.route)
        assertEquals("Girá a la derecha por Calle B", ui.instruction)
        assertEquals("200 m", ui.distanceToNext)
        assertEquals("Después: llegás a tu destino", ui.thenText)
        assertEquals("Calle A", ui.street)
        assertEquals("400 m", ui.remainingDistance)
        assertEquals("1 min", ui.remainingTime)
        assertEquals("14:01", ui.eta)
        assertFalse(ui.offline)
        assertEquals(CameraMode.HeadingUp, ui.camera.mode)
        assertEquals(listOf("En 200 metros, girá a la derecha por Calle B"), vm.drainSpeech())
        // Arrancar no pide nada: la ruta ya está calculada.
        assertEquals(0, routes.requests.size)
    }

    @Test
    fun drivingUpdatesTheBannerAndAnnouncesTheTurn() {
        val vm = started()
        vm.drainSpeech()
        vm.onLocation(Fix(offset(A, 190.0, 2.0), t0 + 30_000, speedMps = 8.0, bearingDeg = 0.0))

        val ui = vm.ui.value
        assertEquals("10 m", ui.distanceToNext)
        assertEquals("210 m", ui.remainingDistance)
        assertEquals(listOf("Girá a la derecha por Calle B"), vm.drainSpeech())
        assertEquals(0.0, ui.courseDeg!!, 1e-9)
        assertEquals(8.0, ui.speedMps!!, 1e-9)
    }

    @Test
    fun leavingTheRouteForMoreThan8SecondsReroutesFromThePosition() {
        val away = offset(A, 100.0, 60.0)
        val detour = listOf(away, offset(B, 0.0, 60.0), C)
        routes.on("POST", "/api/rutas", grafo(detour))
        val vm = started()
        vm.drainSpeech()

        vm.onLocation(Fix(away, t0, speedMps = 6.0))
        clock.ms = t0 + 7_000
        vm.onLocation(Fix(away, t0 + 7_000, speedMps = 6.0))
        assertEquals(0, posts())
        clock.ms = t0 + 8_000
        vm.onLocation(Fix(away, t0 + 8_000, speedMps = 6.0))

        val ui = vm.ui.awaitValue { it.route == detour }
        assertEquals(1, posts())
        val body = ApiJson.parseToJsonElement(routes.requests.first { it.method == "POST" }.body.readUtf8()).jsonObject
        assertEquals(away.lat, body["origen"]!!.jsonObject["lat"]!!.jsonPrimitive.double, 1e-9)
        assertEquals(C.lon, body["destino"]!!.jsonObject["lon"]!!.jsonPrimitive.double, 1e-9)
        assertEquals(ManeuverSource.Geometry, ui.source)
        assertFalse(ui.offRoute)
        assertTrue(vm.drainSpeech().contains(Instructions.REROUTE))
    }

    private fun leaveTheRoute(vm: NavegacionViewModel, away: LatLon) {
        vm.onLocation(Fix(away, t0, speedMps = 6.0))
        clock.ms = t0 + 8_000
        vm.onLocation(Fix(away, t0 + 8_000, speedMps = 6.0))
    }

    /** S32: sin API y sin copia, el recálculo nunca adopta la línea cruda de OSRM: sigue la ruta revisada y lo dice. */
    @Test
    fun aRerouteWithoutApiNeverAdoptsTheRawOsrmLine() {
        val away = offset(A, 100.0, 60.0)
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        val osrmPath = String.format(java.util.Locale.ROOT, "/osrm/route/v1/driving/%.6f,%.6f;%.6f,%.6f", away.lon, away.lat, C.lon, C.lat)
        routes.on("GET", osrmPath, MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        val vm = started()
        vm.drainSpeech()

        leaveTheRoute(vm, away)

        val ui = vm.ui.awaitValue { it.notice == RouteMessages.NO_SAFE_ROUTE }
        assertTrue(routes.paths("GET").toString(), routes.paths("GET").any { it.startsWith(osrmPath) })
        assertEquals(L, ui.route)
        assertFalse(ui.rerouting)
    }

    /** S32, contrato C8: un 409 `SinRutaSegura` al recalcular no cambia la ruta y muestra el mensaje. */
    @Test
    fun aSinRutaSeguraWhileReroutingShowsTheMessage() {
        val away = offset(A, 100.0, 60.0)
        routes.on(
            "POST", "/api/rutas",
            MockResponse().setResponseCode(409).setBody("""{"status":409,"detail":"${RouteMessages.NO_SAFE_ROUTE}","codigo":"SinRutaSegura"}"""),
        )
        val vm = started()

        leaveTheRoute(vm, away)

        val ui = vm.ui.awaitValue { it.notice == RouteMessages.NO_SAFE_ROUTE }
        assertEquals(L, ui.route)
        assertEquals(0, routes.paths("GET").count { it.startsWith("/osrm/") })
    }

    /** S32: la copia muestra que la ruta actual pasa por un bloqueo: se toma el desvío corto de la API (grafo). */
    @Test
    fun theLiveCheckTakesAShortDetourWhenTheCopyShowsTheRouteIsBlocked() {
        val around = listOf(A, offset(A, 70.0, 0.0), offset(A, 70.0, 45.0), offset(A, 130.0, 45.0), offset(A, 130.0, 0.0), B, C)
        routes.on("GET", "/api/public/incidentes", incidentes())
        routes.on("POST", "/api/rutas", grafo(around))
        val checked = mutableListOf<List<LatLon>>()
        val vm = viewModel(object : OfflineRouteFallback {
            override suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome? = null
            override suspend fun crossesBlock(line: List<LatLon>): Boolean { checked += line; return line.size >= 2 && line != around }
        }).also { it.start(casa, found) }
        vm.drainSpeech()

        check(vm)

        assertEquals(around, vm.ui.value.route)
        assertEquals(Instructions.REROUTE_CUT, vm.ui.value.notice)
        assertTrue(checked.isNotEmpty())
        val body = ApiJson.parseToJsonElement(routes.requests.last { it.method == "POST" }.body.readUtf8()).jsonObject
        assertEquals("true", body["preferirGrafo"]!!.jsonPrimitive.content)
    }

    @Test
    fun aConfirmedIncidentOnTheRouteIsShownAndTheApiDetourIsTakenAutomatically() {
        val detour = listOf(A, offset(A, 0.0, 200.0), C)
        routes.on("GET", "/api/public/incidentes", incidentes(B))
        routes.on("POST", "/api/rutas", grafo(detour))
        val vm = started()
        vm.drainSpeech()

        check(vm)

        val ui = vm.ui.value
        assertEquals(detour, ui.route)
        assertEquals(Instructions.REROUTE_CUT, ui.notice)
        // El incidente ya no está en la ruta nueva.
        assertNull(ui.incidentAlert)
        // Hora de llegada nueva: 90 s de la ruta de la API (antes 80 s, «14:01»).
        assertEquals("14:02", ui.eta)
        val spoken = vm.drainSpeech()
        assertTrue(spoken.toString(), spoken.contains(Instructions.REROUTE_CUT))
        assertEquals(1, incidentGets())
        val box = routes.requests.first { it.method == "GET" }.requestUrl!!.queryParameter("bbox")!!.split(',').map { it.toDouble() }
        assertTrue(box[0] < A.lon && box[2] > C.lon && box[1] < A.lat && box[3] > C.lat)
    }

    @Test
    fun anIncidentTheApiCannotAvoidStaysAsABannerWithoutSwitching() {
        routes.on("GET", "/api/public/incidentes", incidentes(B))
        // La API no tiene otra ruta: la alternativa también pasa por la esquina.
        routes.on("POST", "/api/rutas", grafo(L))
        val vm = started()
        vm.drainSpeech()

        check(vm)

        val ui = vm.ui.value
        assertEquals(L, ui.route)
        assertEquals("Incidente confirmado en tu ruta: Calle anegada, a 200 m", ui.incidentAlert)
        assertEquals(1, ui.incidentsNearby.size)
        val spoken = vm.drainSpeech()
        assertEquals(listOf("Incidente confirmado en tu ruta: Calle anegada, a 200 m"), spoken)
        // El mismo incidente no se repite en voz en el próximo chequeo.
        clock.ms = t0 + 45_000
        check(vm)
        assertEquals(emptyList<String>(), vm.drainSpeech())
    }

    @Test
    fun atMostOneRouteRequestEvery15SecondsWithoutNewIncidents() {
        routes.on("GET", "/api/public/incidentes", incidentes())
        routes.on("POST", "/api/rutas", grafo(L))
        val vm = started()

        check(vm)
        clock.ms = t0 + 10_000
        check(vm)
        assertEquals(1, posts())
        assertEquals(2, incidentGets())
        clock.ms = t0 + 15_000
        check(vm)
        assertEquals(2, posts())
        // La misma geometría: no se cambia ni se anuncia nada.
        assertEquals(L, vm.ui.value.route)
        assertNull(vm.ui.value.notice)
    }

    @Test
    fun aNewIncidentOnTheRouteRequestsGraphImmediatelyAt10Seconds() {
        val detour = listOf(A, offset(A, 0.0, 200.0), C)
        routes.on("GET", "/api/public/incidentes", incidentes(), incidentes(B))
        routes.on("POST", "/api/rutas", grafo(L), grafo(detour))
        val vm = started()
        vm.drainSpeech()

        check(vm)
        assertEquals(1, posts())
        // A los 10 s aparece un incidente nuevo sobre la ruta: recalcula sin esperar los 15 s y pide preferirGrafo.
        clock.ms = t0 + 10_000
        check(vm)
        assertEquals(2, posts())
        val lastPost = routes.requests.last { it.method == "POST" && it.path == "/api/rutas" }
        val body = ApiJson.parseToJsonElement(lastPost.body.readUtf8()).jsonObject
        assertEquals("true", body["preferirGrafo"]!!.jsonPrimitive.content)
        assertEquals(detour, vm.ui.value.route)
    }

    @Test
    fun incidentSeenDuringCooldownStillTriggersImmediateRerouteAt10Seconds() {
        val detour = listOf(A, offset(A, 0.0, 200.0), C)
        routes.on("GET", "/api/public/incidentes", incidentes(), incidentes(B), incidentes(B))
        routes.on("POST", "/api/rutas", grafo(L), grafo(detour))
        val vm = started()
        vm.drainSpeech()

        check(vm)
        assertEquals(1, posts())

        // A los 6 s (ej. al volver a la app) aparece el incidente B en plena espera de 10 s.
        clock.ms = t0 + 6_000
        check(vm)
        assertEquals(1, posts())

        // A los 10 s el incidente B todavía debe disparar el recálculo rápido con preferirGrafo=true.
        clock.ms = t0 + 10_000
        check(vm)
        assertEquals(2, posts())
        val lastPost = routes.requests.last { it.method == "POST" && it.path == "/api/rutas" }
        val body = ApiJson.parseToJsonElement(lastPost.body.readUtf8()).jsonObject
        assertEquals("true", body["preferirGrafo"]!!.jsonPrimitive.content)
        assertEquals(detour, vm.ui.value.route)
    }

    @Test
    fun outOfCoverageRouteShowsCoverageWarningWithoutFailingNavigation() {
        val outOfCoverage = found.copy(
            withoutIncidentCoverage = true,
            coverageWarning = RouteMessages.outsideCoverage("destino"),
        )
        val vm = viewModel().also { it.start(casa, outOfCoverage) }

        assertTrue(vm.ui.value.active)
        assertTrue(vm.ui.value.withoutIncidentCoverage)
        assertEquals(RouteMessages.outsideCoverage("destino"), vm.ui.value.coverageWarning)
    }

    @Test
    fun outsideNetworkWithoutOsrmReportsSpecificOutsideNetworkMessage() {
        routes.on("POST", "/api/rutas", MockResponse().setBody("""{"data":{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":null,"ruta":null,"punto":"origen","nearest_cm":45000},"meta":{}}"""))
        val vm = started()
        val trabajo = Place("lugar:3", "Lejos", offset(A, 0.0, -500.0).lat, offset(A, 0.0, -500.0).lon)

        vm.changeDestination(trabajo)

        val ui = vm.ui.awaitValue { it.notice == RouteMessages.outsideNetwork("origen") }
        assertEquals(RouteMessages.outsideNetwork("origen"), ui.notice)
    }

    @Test
    fun a429BacksOffTheRouteRequests() {
        routes.on("GET", "/api/public/incidentes", incidentes())
        routes.on("POST", "/api/rutas", MockResponse().setResponseCode(429))
        val vm = started()

        check(vm)
        assertEquals(1, posts())
        clock.ms = t0 + 31_000
        check(vm)
        assertEquals(2, posts())
        // Segundo 429: espera 60 s.
        clock.ms = t0 + 62_000
        check(vm)
        assertEquals(2, posts())
        clock.ms = t0 + 91_000
        check(vm)
        assertEquals(3, posts())
        assertEquals(L, vm.ui.value.route)
        assertFalse(vm.ui.value.offline)
    }

    @Test
    fun withoutConnectionTheLastRouteIsKeptAndTheBannerSaysSo() {
        routes.on("GET", "/api/public/incidentes", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        val vm = started()

        check(vm)

        assertTrue(vm.ui.value.offline)
        assertEquals(L, vm.ui.value.route)
        assertEquals("Girá a la derecha por Calle B", vm.ui.value.instruction)
        assertEquals("Sin conexión: sin datos en vivo", Instructions.OFFLINE)

        vm.onNetworkLost()
        assertTrue(vm.ui.value.offline)
    }

    @Test
    fun whenTheNetworkComesBackTheLiveCheckRunsAgain() {
        routes.on("GET", "/api/public/incidentes", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START), incidentes())
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START), grafo(L))
        val vm = started()
        check(vm)
        assertTrue(vm.ui.value.offline)

        clock.ms = t0 + 31_000
        vm.onNetworkAvailable()

        vm.ui.awaitValue { !it.offline }
        assertEquals(2, incidentGets())
    }

    @Test
    fun arrivingBelow30MetresEndsTheGuidance() {
        val vm = started()
        vm.drainSpeech()

        vm.onLocation(Fix(offset(C, 0.0, -20.0), t0 + 60_000, speedMps = 3.0))

        assertTrue(vm.ui.value.arrived)
        assertEquals(Instructions.ARRIVED, vm.ui.value.instruction)
        assertEquals(listOf(Instructions.ARRIVED), vm.drainSpeech())
        check(vm)
        assertEquals(0, routes.requests.size)
    }

    /** S26: un lugar guardado tocado durante el viaje pasa a ser el destino (ruta nueva desde la posición). */
    @Test
    fun aFavoriteTappedWhileDrivingBecomesTheNewDestination() {
        val trabajoPoint = offset(A, 0.0, -300.0)
        val trabajo = Place("lugar:2", "Trabajo", trabajoPoint.lat, trabajoPoint.lon)
        routes.on("POST", "/api/rutas", grafo(listOf(A, trabajoPoint)))
        val vm = started()
        vm.drainSpeech()

        vm.changeDestination(trabajo)

        val ui = vm.ui.awaitValue { it.route == listOf(A, trabajoPoint) }
        assertEquals(trabajo, ui.destination)
        assertEquals(1, posts())
        val body = ApiJson.parseToJsonElement(routes.requests.first { it.method == "POST" }.body.readUtf8()).jsonObject
        assertEquals(trabajoPoint.lon, body["destino"]!!.jsonObject["lon"]!!.jsonPrimitive.double, 1e-9)
        assertFalse(ui.arrived)
    }

    /** Volver a la app y recuperar la red a la vez no duplica el chequeo. */
    @Test
    fun resumeAndNetworkTogetherCheckOnce() {
        routes.on("GET", "/api/public/incidentes", incidentes())
        routes.on("POST", "/api/rutas", grafo(L))
        val vm = started()

        vm.onResume()
        val until = System.currentTimeMillis() + 5_000
        while (posts() == 0 && System.currentTimeMillis() < until) Thread.sleep(20)
        assertEquals(1, posts())
        vm.onNetworkAvailable()

        Thread.sleep(300)
        assertEquals(1, incidentGets())
    }

    @Test
    fun cameraMuteAndStop() {
        val vm = started()
        vm.toggleCamera()
        assertEquals(CameraMode.NorthUp, vm.ui.value.camera.mode)
        vm.onUserPan()
        assertTrue(vm.ui.value.camera.showRecenter)
        vm.recenter()
        assertFalse(vm.ui.value.camera.showRecenter)

        vm.drainSpeech()
        vm.toggleMute()
        assertTrue(vm.ui.value.muted)
        vm.onLocation(Fix(offset(A, 190.0, 0.0), t0 + 30_000, speedMps = 8.0))
        assertEquals(emptyList<String>(), vm.drainSpeech())

        vm.stop()
        assertFalse(vm.ui.value.active)
        check(vm)
        assertEquals(0, routes.requests.size)
    }
}
