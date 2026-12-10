package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.clima.ClimaRepository
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.map.BBox
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.report.CatalogRepository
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
import com.visordatossig.alerta.route.RouteMessages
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
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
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
            ClimaRepository(incidentes),
            CatalogRepository(incidentes),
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

    /** S26: los lugares guardados se dibujan en el mapa; tocar uno lo pone como destino (ruta con maniobras). */
    @Test
    fun savedPlacesAreOnTheMapAndATapRoutesThere() {
        routes.on("GET", "/api/lugares", lugares)
        // Ruta primero por el grafo Rust de la API; las maniobras salen de OSRM con puntos de paso sobre esa geometría.
        routes.on(
            "POST", "/api/rutas",
            MockResponse().setBody(
                """{"data":{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
                    """"coordinates":[[-63.18,-17.78],[-63.19,-17.79],[-63.20,-17.80]]},"distanciaM":3000.0,"duracionS":300.0,"tramos":[]}},"meta":{}}"""
            ),
        )
        val vm = viewModel()

        vm.loadSaved()

        val saved = vm.route.awaitValue { it.saved.isNotEmpty() }.saved
        val markers = Favoritos.markers(saved)
        assertEquals(listOf("lugar:p1", "lugar:p2"), markers.map { it.id })
        assertEquals(listOf("Casa", "Trabajo"), markers.map { it.label })
        assertFalse(vm.route.value.searchOpen)

        vm.chooseFavorite(markers[1])

        val route = vm.route.awaitValue { !it.computing && it.outcome != null }
        assertEquals(Place("lugar:p2", "Trabajo", -17.80, -63.20), route.destination)
        assertEquals(listOf("/api/rutas"), routes.paths("POST"))
        val found = route.outcome as RouteOutcome.Found
        assertEquals("grafo", found.motor)
        assertTrue(found.maneuvers.isNotEmpty())
        assertTrue(routes.paths("GET").toString(), routes.paths("GET").any { it.startsWith("/osrm/route/v1/driving/") && it.contains("steps=true") })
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
    fun whenTheLocalEngineFailsThereIsNoRouteAndTheS32Message() {
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        offlineAnswer = RouteOutcome.Error(OfflineCopyMessages.NO_COPY)

        assertEquals(RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, unreachable = true, noSafeRoute = true), chooseAndAwait(viewModel()))
    }

    /** S32: sin conexión y sin copia (ciudadanía incluida) no se muestra ninguna ruta, tampoco la de OSRM. */
    @Test
    fun withoutConnectionAndWithoutACopyThereIsNoRoute() {
        routes.on("POST", "/api/rutas", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        offlineAnswer = null

        val outcome = chooseAndAwait(viewModel())

        assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.unreachable && outcome.noSafeRoute)
        assertEquals(RouteMessages.NO_SAFE_ROUTE, (outcome as RouteOutcome.Error).message)
        assertNull(outcome.offline)
    }

    @Test
    fun whenTheApiAnswersTheOfflineCopyIsNotUsed() {
        routes.on("POST", "/api/rutas", MockResponse().setBody("""{"data":{"motor":"grafo","resultado":"SinRuta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null},"meta":{}}"""))
        offlineAnswer = offlineFound

        // Grafo primero: SinRuta no consulta OSRM, así que OSRM no figura como caído.
        assertEquals(RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", false), chooseAndAwait(viewModel()))
        assertEquals(emptyList<Pair<LatLon, LatLon>>(), offlineCalls)
        assertTrue(routes.paths("GET").toString(), routes.paths("GET").none { it.startsWith("/osrm/") })
    }

    // ---- Radar de calle (S22) ----

    private val caja = BBox(-63.20, -17.80, -63.16, -17.76)
    private val camara = MapCamera(LatLon(-17.78, -63.18), 14.0)

    @Test
    fun theRadarKeepsTheMapCenterForTheSheetDistances() {
        routes.on("GET", "/api/public/incidentes", MockResponse().setBody("""{"data":{"type":"FeatureCollection","features":[]},"meta":{}}"""))
        val vm = viewModel()

        vm.onCameraIdle(caja, camara)

        assertEquals(LatLon(-17.78, -63.18), vm.map.value.center)
        assertTrue(vm.map.awaitValue { it.incidentsLoaded }.incidents.isEmpty())
    }

    @Test
    fun withoutConnectionTheRadarSaysItIsOfflineAndKeepsTheLastIncidents() {
        routes.on("GET", "/api/public/incidentes", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        val vm = viewModel()

        vm.onCameraIdle(caja, camara)

        val map = vm.map.awaitValue { it.incidentsError != null }
        assertTrue(map.incidentsOffline)
    }

    @Test
    fun anApiProblemIsAnErrorNotOffline() {
        routes.on("GET", "/api/public/incidentes", MockResponse().setResponseCode(503))
        val vm = viewModel()

        vm.onCameraIdle(caja, camara)

        val map = vm.map.awaitValue { it.incidentsError != null }
        assertFalse(map.incidentsOffline)
    }

    @Test
    fun theRainBannerComesFromThePublicAlertOnlyWhenItIsActive() {
        routes.on(
            "GET", "/api/public/clima/alerta",
            MockResponse().setBody(
                """{"data":{"idAlerta":7,"nivel":"Amarilla","alertaActiva":true,"aplicaA":"AguaDrenaje","mensaje":"Alerta Amarilla por lluvia para zonas anegables (Agua y drenaje).",""" +
                    """"lluviaObservadaMm":4.0,"precipitacionMm":18.0,"precipitacionMaxHorariaMm":null,"umbralMm":15.0,"fuenteUmbral":null,"fuente":"Open-Meteo",""" +
                    """"fechaPronostico":"2026-12-09T15:00:00+00:00","vigenteDesde":null,"vigenteHasta":null,"desactualizado":false,"atribucion":"Open-Meteo"},"meta":{}}"""
            ),
        )
        val vm = viewModel()

        vm.loadRain()

        val banner = vm.rain.awaitValue { it != null }!!
        assertEquals("Amarilla", banner.nivel)
        assertEquals("Lluvia observada: 4 mm · Pronóstico: 18 mm", banner.lluvia)
        assertEquals(listOf("/api/public/clima/alerta"), routes.paths("GET"))
    }

    @Test
    fun theRainBannerGoesAwayWhenTheAlertIsNoLongerActive() {
        routes.on(
            "GET", "/api/public/clima/alerta",
            MockResponse().setBody(
                """{"data":{"nivel":"Roja","alertaActiva":true,"aplicaA":"AguaDrenaje","mensaje":"Alerta Roja por lluvia para zonas anegables (Agua y drenaje).","fuente":"Open-Meteo","desactualizado":false},"meta":{}}"""
            ),
            MockResponse().setBody(
                """{"data":{"nivel":"SinUmbralCalibrado","alertaActiva":false,"aplicaA":"AguaDrenaje","mensaje":"Sin umbral calibrado.","fuente":"Open-Meteo","desactualizado":false},"meta":{}}"""
            ),
        )
        val vm = viewModel()

        vm.loadRain()
        assertEquals("Roja", vm.rain.awaitValue { it != null }!!.nivel)
        vm.loadRain()

        assertNull(vm.rain.awaitValue { it == null })
        assertEquals(2, routes.requests.size)
    }

    @Test
    fun noRainBannerWhenTheCallFails() {
        routes.on("GET", "/api/public/clima/alerta", MockResponse().setResponseCode(503))
        val vm = viewModel()

        vm.loadRain()

        assertEquals(1, waitForRequests(1))
        assertNull(vm.rain.value)
    }

    @Test
    fun holdingReportOpensThePickerWithTheCatalogueTypes() {
        routes.on(
            "GET", "/api/public/tipos-incidente",
            MockResponse().setBody(
                """{"data":{"categorias":[{"categoria":"AguaDrenaje","nombre":"Agua y drenaje","tipos":[{"idTipo":1,"codigo":"CalleAnegada","nombre":"Calle anegada","restriccionRuteo":"Bloqueo","vigenciaPorDefectoHoras":6,"vigenciaHastaResolver":false,"muestraAvisoSeguridad":false}]}],""" +
                    """"avisoSeguridad":{"texto":"Aviso","numerosEmergencia":[],"numerosVerificados":false}},"meta":{}}"""
            ),
        )
        val vm = viewModel()

        vm.openPicker()

        val picker = vm.picker.awaitValue { it.open && !it.loading }
        assertEquals(listOf("Agua y drenaje"), picker.sections.map { it.nombre })
        assertEquals(listOf("Calle anegada"), picker.sections.single().tipos.map { it.nombre })
        assertNull(picker.error)

        vm.closePicker()
        assertFalse(vm.picker.value.open)
    }

    @Test
    fun aPickerWithoutCatalogueShowsTheError() {
        routes.on("GET", "/api/public/tipos-incidente", MockResponse().setResponseCode(503))
        val vm = viewModel()

        vm.openPicker()

        val picker = vm.picker.awaitValue { !it.loading && it.error != null }
        assertTrue(picker.open)
        assertNotNull(picker.error)
        assertTrue(picker.sections.isEmpty())
    }

    // ---- Búsqueda de destino (S22, S24): «manz» con la respuesta real de Photon ----

    private fun photon(name: String) =
        MockResponse().setHeader("Content-Type", "application/json").setBody(com.visordatossig.alerta.route.RouteRepositoryTest.photonFixture(name))

    @Test
    fun typingManzShowsThePhotonPlaces() {
        routes.on("GET", "/photon/api", photon("manz"))
        val vm = viewModel()

        vm.onQueryChange("manz")

        val route = vm.route.awaitValue { !it.searching && (it.results.isNotEmpty() || it.searchError != null) }
        assertNull(route.searchError)
        assertEquals(6, route.results.size)
        assertEquals("Manzana Uno, Centro, Santa Cruz de la Sierra", route.results.first().label)
        assertEquals(listOf("/photon/api?q=manz&lat=-17.7834&lon=-63.1821&limit=6"), routes.paths("GET"))
        assertEquals(SearchHint.None, searchHint(route, savedMatches = 0))
    }

    @Test
    fun whileTheDebounceIsPendingItSaysSearchingNotNotFound() {
        routes.on("GET", "/photon/api", photon("manz"))
        val vm = viewModel()

        vm.onQueryChange("manz")

        // Antes de que venza la espera de 400 ms: todavía no hay pedido ni respuesta.
        val pending = vm.route.value
        assertEquals(0, routes.requests.size)
        assertTrue(pending.searching)
        assertEquals(SearchHint.Searching, searchHint(pending, savedMatches = 0))
        vm.route.awaitValue { it.results.isNotEmpty() }
    }

    @Test
    fun aNewLetterWhileARequestIsInFlightKeepsSearching() {
        routes.on("GET", "/photon/api", photon("manz").setBodyDelay(300, java.util.concurrent.TimeUnit.MILLISECONDS))
        val vm = viewModel()

        vm.onQueryChange("man")
        assertEquals(1, waitForRequests(1))
        vm.onQueryChange("manz")

        assertEquals(SearchHint.Searching, searchHint(vm.route.value, savedMatches = 0))
        val route = vm.route.awaitValue { !it.searching }
        assertEquals(6, route.results.size)
        assertEquals("manz", route.query)
    }

    @Test
    fun aNetworkErrorShowsTheErrorBannerNotNotFound() {
        routes.on("GET", "/photon/api", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        val vm = viewModel()

        vm.onQueryChange("manz")

        val route = vm.route.awaitValue { !it.searching && it.searchError != null }
        assertEquals(com.visordatossig.alerta.route.RouteMessages.SEARCH_FAILED, route.searchError)
        assertEquals(SearchHint.Error(com.visordatossig.alerta.route.RouteMessages.SEARCH_FAILED), searchHint(route, savedMatches = 0))
    }

    @Test
    fun anUnreadableAnswerShowsTheErrorBannerNotNotFound() {
        routes.on("GET", "/photon/api", MockResponse().setHeader("Content-Type", "application/json").setBody("""{"features":[{"geometry":"""))
        val vm = viewModel()

        vm.onQueryChange("manz")

        val route = vm.route.awaitValue { !it.searching && it.searchError != null }
        assertEquals(SearchHint.Error(com.visordatossig.alerta.route.RouteMessages.SEARCH_FAILED), searchHint(route, savedMatches = 0))
    }

    @Test
    fun onlyAnAnsweredEmptySearchSaysNotFound() {
        routes.on("GET", "/photon/api", MockResponse().setHeader("Content-Type", "application/json").setBody("""{"type":"FeatureCollection","features":[]}"""))
        val vm = viewModel()

        vm.onQueryChange("hub40")

        val route = vm.route.awaitValue { !it.searching }
        assertEquals(1, routes.requests.size)
        assertEquals(SearchHint.NotFound, searchHint(route, savedMatches = 0))
        // Con un lugar guardado que coincide no se dice «No encontramos».
        assertEquals(SearchHint.None, searchHint(route, savedMatches = 1))
    }

    @Test
    fun shortQueriesAndAnEmptyBoxDoNotSearch() {
        val vm = viewModel()

        vm.onQueryChange("ma")
        assertEquals(SearchHint.None, searchHint(vm.route.value, savedMatches = 0))
        vm.onQueryChange("")
        assertEquals(SearchHint.Prompt, searchHint(vm.route.value, savedMatches = 0))
        assertEquals(SearchHint.None, searchHint(vm.route.value, savedMatches = 2))
        assertFalse(vm.route.value.searching)
        Thread.sleep(CiudadanoCopy.DEBOUNCE_MS + 100)
        assertEquals(0, routes.requests.size)
    }

    private fun waitForRequests(n: Int): Int {
        val end = System.currentTimeMillis() + 5_000
        while (routes.requests.size < n && System.currentTimeMillis() < end) Thread.sleep(20)
        Thread.sleep(100)
        return routes.requests.size
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
    }
}
