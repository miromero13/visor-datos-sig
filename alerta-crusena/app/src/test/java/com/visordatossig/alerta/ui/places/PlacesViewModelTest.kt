package com.visordatossig.alerta.ui.places

import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.places.PlacesMessages
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import com.visordatossig.alerta.testing.problemJson
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** PT-24: pantalla «Mis lugares» (lista, alta con nombre desde el mapa o la ubicación, avisos y borrado). */
class PlacesViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher
    private var gps: LatLon? = LatLon(-17.7833, -63.1821)

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel() = PlacesViewModel(
        PlacesRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(LugaresApi::class.java)),
        LocationProvider { gps },
    )

    private fun lugar(id: String, nombre: String, recibir: Boolean = true, lat: Double = -17.7833, lon: Double = -63.1821) =
        """{"id":"$id","nombre":"$nombre","lat":$lat,"lon":$lon,"recibirAvisos":$recibir,"fechaAlta":"2026-12-09T10:00:00+00:00"}"""

    private fun lista(vararg items: String, maximo: Int = 10) =
        MockResponse().setBody("""{"data":{"items":[${items.joinToString(",")}],"maximo":$maximo},"meta":{}}""")

    private fun creado(json: String) = MockResponse().setResponseCode(201).setBody("""{"data":$json,"meta":{}}""")

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    @Test
    fun showsTheSavedPlacesAndHowManyOfTheServerLimit() {
        routes.on("GET", "/api/lugares", lista(lugar(CASA, "Casa"), lugar(TRABAJO, "Trabajo", recibir = false)))

        val ui = viewModel().ui.awaitValue { !it.loading }

        assertEquals(listOf("Casa", "Trabajo"), ui.items.map { it.nombre })
        assertEquals("Guardaste 2 de 10 lugares.", ui.summary)
        assertNull(ui.error)
    }

    @Test
    fun aListErrorShowsTheApiMessage() {
        routes.on("GET", "/api/lugares", problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."))

        val ui = viewModel().ui.awaitValue { !it.loading }

        assertEquals("Las notificaciones no están disponibles. Volvé a intentar en unos minutos.", ui.error)
    }

    @Test
    fun addingFromTheCurrentLocationSendsTheNameAndTheGpsPoint() {
        routes.on("GET", "/api/lugares", lista())
        routes.on("POST", "/api/lugares", creado(lugar(CASA, "Casa")))
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.startAdd()
        vm.setName("  Casa ")
        vm.useCurrentLocation()
        vm.ui.awaitValue { it.draft?.point != null }
        vm.save()

        val ui = vm.ui.awaitValue { it.draft == null }
        val body = ApiJson.parseToJsonElement(routes.requests.single { it.method == "POST" }.body.readUtf8()).jsonObject
        assertEquals("Casa", body["nombre"]!!.jsonPrimitive.content)
        assertEquals(-17.7833, body["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(-63.1821, body["lon"]!!.jsonPrimitive.double, 0.0)
        assertEquals(true, body["recibirAvisos"]!!.jsonPrimitive.boolean)
        assertEquals(listOf("Casa"), ui.items.map { it.nombre })
        assertEquals("Guardaste «Casa».", ui.message)
    }

    @Test
    fun addingFromTheMapUsesThePointUnderThePinAndTheNoticeChoice() {
        routes.on("GET", "/api/lugares", lista())
        routes.on("POST", "/api/lugares", creado(lugar(CASA, "Mercado", recibir = false, lat = -17.79, lon = -63.17)))
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.startAdd()
        vm.setName("Mercado")
        vm.setPointFromMap(LatLon(-17.79, -63.17))
        vm.setDraftNotices(false)
        vm.save()

        vm.ui.awaitValue { it.draft == null }
        val body = ApiJson.parseToJsonElement(routes.requests.single { it.method == "POST" }.body.readUtf8()).jsonObject
        assertEquals(-17.79, body["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(false, body["recibirAvisos"]!!.jsonPrimitive.boolean)
    }

    @Test
    fun withoutAPointNothingIsSentAndThePersonIsTold() {
        routes.on("GET", "/api/lugares", lista())
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.startAdd()
        vm.setName("Casa")
        vm.save()

        assertEquals(PlacesMessages.SIN_UBICACION, vm.ui.value.draft!!.error)
        assertEquals(0, routes.requests.count { it.method == "POST" })
    }

    @Test
    fun withoutGpsTheDraftExplainsHowToContinue() {
        gps = null
        routes.on("GET", "/api/lugares", lista())
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.startAdd()
        vm.useCurrentLocation()

        val draft = vm.ui.awaitValue { it.draft?.locating == false }.draft!!
        assertNull(draft.point)
        assertEquals(PlacesMessages.SIN_GPS, draft.error)
    }

    @Test
    fun theServerLimitMessageIsShownAndTheDraftStays() {
        val limite = "Ya guardaste 10 lugares, el máximo. Borrá uno para guardar otro."
        routes.on("GET", "/api/lugares", lista())
        routes.on("POST", "/api/lugares", problem(409, limite))
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.startAdd()
        vm.setName("Otro")
        vm.setPointFromMap(LatLon(-17.79, -63.17))
        vm.save()

        val draft = vm.ui.awaitValue { it.draft?.error != null }.draft!!
        assertEquals(limite, draft.error)
        assertEquals("Otro", draft.nombre)
    }

    @Test
    fun turningNoticesOffPatchesThePlaceInPlace() {
        routes.on("GET", "/api/lugares", lista(lugar(CASA, "Casa"), lugar(TRABAJO, "Trabajo")))
        routes.on("PATCH", "/api/lugares/$CASA", MockResponse().setResponseCode(200).setBody("""{"data":${lugar(CASA, "Casa", recibir = false)},"meta":{}}"""))
        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }

        vm.setNotices(loaded.items.first(), false)

        val ui = vm.ui.awaitValue { it.items.firstOrNull()?.recibirAvisos == false && it.busy.isEmpty() }
        assertEquals(listOf(CASA to false, TRABAJO to true), ui.items.map { it.id to it.recibirAvisos })
        assertNull(ui.message)
    }

    @Test
    fun renamingPatchesThePlaceName() {
        routes.on("GET", "/api/lugares", lista(lugar(CASA, "Casa")))
        routes.on("PATCH", "/api/lugares/$CASA", MockResponse().setResponseCode(200).setBody("""{"data":${lugar(CASA, "Mi casa")},"meta":{}}"""))
        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }

        vm.rename(loaded.items.first(), "Mi casa")

        val ui = vm.ui.awaitValue { it.items.firstOrNull()?.nombre == "Mi casa" && it.busy.isEmpty() }
        assertEquals("Cambiaste el nombre a «Mi casa».", ui.message)
    }

    @Test
    fun deletingRemovesThePlaceAndAnErrorKeepsIt() {
        routes.on("GET", "/api/lugares", lista(lugar(CASA, "Casa"), lugar(TRABAJO, "Trabajo")))
        routes.on("DELETE", "/api/lugares/$CASA", MockResponse().setResponseCode(204))
        routes.on("DELETE", "/api/lugares/$TRABAJO", problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."))
        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }

        vm.delete(loaded.items[0])
        assertEquals("Borraste «Casa».", vm.ui.awaitValue { it.items.size == 1 && it.busy.isEmpty() }.message)
        vm.delete(loaded.items[1])

        val ui = vm.ui.awaitValue { it.message != null && it.busy.isEmpty() && it.message!!.startsWith("Las") }
        assertEquals(listOf("Trabajo"), ui.items.map { it.nombre })
    }

    private companion object {
        const val CASA = "aaaaaaaa-0000-4000-8000-000000000001"
        const val TRABAJO = "aaaaaaaa-0000-4000-8000-000000000002"
        const val NUEVO = "aaaaaaaa-0000-4000-8000-000000000003"
    }
}
