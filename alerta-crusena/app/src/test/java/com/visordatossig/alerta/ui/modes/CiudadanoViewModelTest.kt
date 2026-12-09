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
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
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
    fun aPendingReportNoticeIsLeftForTheValidatorMode() {
        val target = NotificationTarget.ReportePendiente(ID)
        router.open(target)

        viewModel()

        assertEquals(target, router.target.value)
        assertEquals(0, routes.requests.size)
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
    }
}
