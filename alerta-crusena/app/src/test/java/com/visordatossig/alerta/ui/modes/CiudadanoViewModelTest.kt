package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.map.IncidentLocator
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.offline.OfflineCopyMessages
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteOutcome
import okhttp3.mockwebserver.SocketPolicy
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** Mapa ciudadano: lugares guardados como destinos rápidos (PT-24) y avisos tocados que abren el incidente (PT-28). */
class CiudadanoViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher
    private val router = NotificationRouter()

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() = server.shutdown()

    /** Equipo sin conexión: registra los pedidos y responde [offlineAnswer] (null = cuenta ciudadana). */
    private val offlineCalls = mutableListOf<Pair<LatLon, LatLon>>()
    private var offlineAnswer: RouteOutcome? = null
    private var offline = OfflineRouteFallback { o, d -> offlineCalls += o to d; offlineAnswer }

    private fun viewModel(): CiudadanoViewModel {
        val retrofit = apiRetrofit(server.url("/").toString(), OkHttpClient())
        val incidentes = retrofit.create(IncidentesApi::class.java)
        val places = PlacesRepository(retrofit.create(LugaresApi::class.java))
        val publicos = PublicIncidentsRepository(incidentes)
        return CiudadanoViewModel(
            publicos,
            RouteRepository(retrofit.create(MapServerApi::class.java), incidentes),
            LocationProvider { LatLon(-17.78, -63.18) },
            places,
            IncidentLocator(places, publicos),
            router,
            offline,
        )
    }

    private val lugares = MockResponse().setBody(
        """{"data":{"items":[{"id":"p1","nombre":"Casa","lat":-17.78,"lon":-63.18,"recibirAvisos":true},""" +
            """{"id":"p2","nombre":"Trabajo","lat":-17.80,"lon":-63.20,"recibirAvisos":false}],"maximo":10},"meta":{}}"""
    )

    @Test
    fun openingTheSearchOffersTheSavedPlaces() {
        routes.on("GET", "/api/lugares", lugares)
        val vm = viewModel()

        vm.openSearch()

        val route = vm.route.awaitValue { it.saved.isNotEmpty() }
        assertEquals(listOf("Casa", "Trabajo"), route.saved.map { it.nombre })
        assertNull(route.savedError)
    }

    @Test
    fun aTappedNearbyNoticeSelectsTheIncidentAndCentersTheMapOnIt() {
        routes.on("GET", "/api/lugares", lugares)
        routes.on(
            "GET", "/api/public/incidentes",
            MockResponse().setBody(
                """{"data":{"type":"FeatureCollection","features":[{"type":"Feature","id":"$ID","geometry":{"type":"Point","coordinates":[-63.181,-17.781]},""" +
                    """"properties":{"idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje","estado":"Validado","vigenteHasta":null,"derivadoA":null}}]},"meta":{}}"""
            ),
        )
        router.open(NotificationTarget.IncidenteCerca(ID))

        val map = viewModel().map.awaitValue { it.selected != null }

        assertEquals(ID, map.selected!!.id)
        assertEquals(LatLon(-17.781, -63.181), map.focusOn)
        assertNull(router.target.value)
    }

    @Test
    fun aNoticeForAnIncidentNoLongerPublicExplainsIt() {
        routes.on("GET", "/api/lugares", lugares)
        routes.on("GET", "/api/public/incidentes", MockResponse().setBody("""{"data":{"type":"FeatureCollection","features":[]},"meta":{}}"""))
        router.open(NotificationTarget.IncidenteCerca(ID))

        val map = viewModel().map.awaitValue { it.notice != null }

        assertEquals(IncidentLocator.NOT_FOUND, map.notice)
        assertNull(map.selected)
    }

    @Test
    fun aTappedReportStateNoticeOpensMyReportsOnThatReport() {
        router.open(NotificationTarget.CambioEstadoReporte(ID))
        val vm = viewModel()

        val map = vm.map.awaitValue { it.openReport != null }

        assertEquals(ID, map.openReport)
        assertNull(map.selected)
        assertNull(map.notice)
        assertNull(router.target.value)
        // Sin coordenadas en el aviso: no se busca nada en el mapa público; «Mis reportes» lee /api/incidentes/mios.
        assertEquals(0, routes.requests.size)

        vm.reportOpened()
        assertNull(vm.map.value.openReport)
    }

    @Test
    fun aPendingReportNoticeIsLeftForTheValidatorMode() {
        val target = NotificationTarget.ReportePendiente(ID)
        router.open(target)

        viewModel()

        assertEquals(target, router.target.value)
        assertEquals(0, routes.requests.size)
    }

    private val destino = Place("p1", "Casa", -17.80, -63.20)

    private fun chooseAndAwait(vm: CiudadanoViewModel): RouteOutcome {
        vm.chooseDestination(destino)
        return vm.route.awaitValue { !it.computing && it.outcome != null }.outcome!!
    }

    private val offlineFound = RouteOutcome.Found(
        listOf(LatLon(-17.78, -63.18), LatLon(-17.80, -63.20)), "grafo", 3000.0, 300.0, "2026-12-07T21:21:35+00:00", false,
        offline = OfflineCalculation("2026-12-09T15:00:00+00:00"),
    )

    @Test
    fun aTeamAccountWithoutConnectionGetsTheOfflineRoute() {
        // Sin OSRM ni API (todo responde 404 o cae): la API no responde → ruta en el teléfono.
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        offlineAnswer = offlineFound

        val outcome = chooseAndAwait(viewModel())

        assertEquals(offlineFound, outcome)
        assertEquals(listOf(LatLon(-17.78, -63.18) to LatLon(-17.80, -63.20)), offlineCalls)
    }

    @Test
    fun aTeamAccountWithoutACopySeesTheNoCopyMessage() {
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        offlineAnswer = RouteOutcome.Error(OfflineCopyMessages.NO_COPY)

        assertEquals(RouteOutcome.Error(OfflineCopyMessages.NO_COPY), chooseAndAwait(viewModel()))
    }

    @Test
    fun aCitizenWithoutConnectionKeepsTheOnlineError() {
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        offlineAnswer = null

        val outcome = chooseAndAwait(viewModel())

        assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.unreachable && outcome.message != OfflineCopyMessages.NO_COPY)
        assertNull(outcome.offline)
    }

    @Test
    fun whenTheApiAnswersTheOfflineCopyIsNotUsed() {
        routes.on("POST", "/api/rutas", MockResponse().setBody("""{"data":{"motor":"grafo","resultado":"SinRuta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null},"meta":{}}"""))
        offlineAnswer = offlineFound

        assertEquals(RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", true), chooseAndAwait(viewModel()))
        assertEquals(emptyList<Pair<LatLon, LatLon>>(), offlineCalls)
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
    }
}
