package com.visordatossig.alerta.ui.cuadrilla

import com.visordatossig.alerta.cuadrilla.CuadrillaRepository
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.ExecutionScheduler
import com.visordatossig.alerta.cuadrilla.ExecutionSender
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.report.PhotoProcessor
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.testing.FakePendingExecutionDao
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import com.visordatossig.alerta.testing.problemJson
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset

/** E7 / PT-27: ViewModel del modo Cuadrilla (órdenes propias, ruta con respaldo offline, ejecución offline y 403/404). */
class CuadrillaViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    @get:Rule
    val temp = TemporaryFolder()

    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher
    private lateinit var dao: FakePendingExecutionDao
    private var gps: LatLon? = LatLon(-17.7900, -63.1850)
    private var offlineFallback: OfflineRouteFallback = OfflineRouteFallback { _, _ -> null }
    private var scheduled = 0
    private val clock = Clock.fixed(Instant.parse("2026-12-09T14:30:00Z"), ZoneOffset.ofHours(-4))

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
        dao = FakePendingExecutionDao()
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(): CuadrillaViewModel {
        val retrofit = apiRetrofit(server.url("/").toString(), OkHttpClient())
        val cuadrillasApi = retrofit.create(CuadrillasApi::class.java)
        val incidentesApi = retrofit.create(IncidentesApi::class.java)
        val mapServerApi = retrofit.create(MapServerApi::class.java)
        val sender = ExecutionSender(dao, cuadrillasApi, clock)
        val repo = CuadrillaRepository(dao, sender, cuadrillasApi, ExecutionScheduler { scheduled++ }, clock, newKey = { "key-vm-1" })
        return CuadrillaViewModel(
            cuadrilla = repo,
            routeRepository = RouteRepository(mapServerApi, incidentesApi),
            offlineRoute = offlineFallback,
            location = LocationProvider { gps },
            photos = PhotoProcessor(),
            photoDir = temp.root,
        )
    }

    private fun orderJson(id: String = ORDER_1, estado: String = "Asignada", prioridad: String = "Alta") = """
        {
          "id": "$id",
          "tipo": "Correctiva",
          "estado": "$estado",
          "prioridad": "$prioridad",
          "indicaciones": "Limpiar sumidero",
          "fechaAsignacion": "2026-12-09T12:00:00Z",
          "incidente": {
            "id": "inc-1",
            "codigoSeguimiento": "AC-2026-0009",
            "tipo": "Sumidero tapado",
            "categoria": "AguaDrenaje",
            "estado": "Validado",
            "lat": -17.7833,
            "lon": -63.1821,
            "descripcion": "Agua acumulada"
          },
          "ejecuciones": []
        }
    """.trimIndent()

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    @Test
    fun loadsCrewsOrdersAndSupportsHandsFreeToggle() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))

        val vm = viewModel()
        val ui = vm.ui.awaitValue { !it.loading }

        assertEquals(1, ui.orders.size)
        assertEquals(ORDER_1, ui.orders.single().id)
        assertFalse(ui.handsFree)

        vm.setHandsFree(true)
        assertTrue(vm.ui.value.handsFree)
    }

    @Test
    fun openingOrderComputesOfflineFallbackRouteWhenApiIsUnreachable() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", MockResponse().setBody("""{"data":${orderJson()},"meta":{}}"""))
        routes.on("POST", "/api/rutas", problem(503, "Ruteo no disponible"))
        offlineFallback = OfflineRouteFallback { origin, dest ->
            RouteOutcome.Found(
                geometry = listOf(origin, dest),
                motor = "grafo",
                distanceM = 1200.0,
                durationS = 180.0,
                osmSnapshot = "2026-12-07T21:21:35Z",
                osrmUnavailable = true,
                offline = OfflineCalculation("2026-12-09T13:00:00Z"),
            )
        }

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())

        val detail = vm.ui.awaitValue { it.detail?.route is RouteOutcome.Found }.detail!!
        val found = detail.route as RouteOutcome.Found
        assertNotNull(found.offline)
        assertEquals("2026-12-09T13:00:00Z", found.offline!!.restrictionsAt)
        assertEquals(CuadrillaPane.Detail, vm.ui.value.pane)
    }

    @Test
    fun foreignOrder404RemovesOrderAndShowsGracefulMessage() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", problem(404, "La orden no existe."))

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Orders && it.message != null }
        assertTrue(ui.orders.isEmpty())
        assertEquals("La orden no existe.", ui.message)
        assertNull(ui.detail)
    }

    @Test
    fun offlineExecutionQueuesAndUpdatesUnsentList() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", MockResponse().setBody("""{"data":${orderJson()},"meta":{}}"""))
        routes.on("POST", "/api/cuadrillas/ordenes/$ORDER_1/ejecutar", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST))

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())
        vm.startExecution()
        vm.selectResult(ExecutionResult.Resuelto)
        vm.setObservation("Destapado sin señal")
        vm.submitExecution()

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Orders && it.unsent.isNotEmpty() }
        assertEquals(1, ui.unsent.size)
        assertEquals(QueueState.PENDING, ui.unsent.single().estado)
        assertEquals("key-vm-1", ui.unsent.single().idempotencyKey)
        assertEquals(1, scheduled)
        assertNotNull(ui.message)
    }

    private companion object {
        const val ORDER_1 = "11111111-2222-4333-8444-555555555555"
    }
}
