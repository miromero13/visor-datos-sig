package com.visordatossig.alerta.ui.cuadrilla

import com.visordatossig.alerta.cuadrilla.CuadrillaRepository
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.ExecutionScheduler
import com.visordatossig.alerta.cuadrilla.ExecutionSender
import com.visordatossig.alerta.cuadrilla.ModoCuadrilla
import com.visordatossig.alerta.cuadrilla.ModoCuadrillaStore
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.report.PhotoProcessor
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.testing.FakePendingExecutionDao
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemoryStorage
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
    private var prefs = MemoryStorage()
    private val router = NotificationRouter()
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
            modos = ModoCuadrillaStore(prefs),
            router = router,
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

    @Test
    fun chosenModeIsPersistedAndRestoredOnNextOpen() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[]},"meta":{}}"""))

        val first = viewModel()
        assertEquals(ModoCuadrilla.Turno, first.ui.value.modo)
        first.setModo(ModoCuadrilla.ManosLibres)
        assertEquals(ModoCuadrilla.ManosLibres, first.ui.value.modo)
        assertTrue(first.ui.value.handsFree)
        assertEquals("ManosLibres", prefs.get(ModoCuadrillaStore.KEY))

        val reopened = viewModel()
        assertEquals(ModoCuadrilla.ManosLibres, reopened.ui.value.modo)
        assertTrue(reopened.ui.value.handsFree)

        // El interruptor anterior sigue funcionando y también queda guardado.
        reopened.setHandsFree(false)
        assertEquals(ModoCuadrilla.Turno, reopened.ui.value.modo)
        assertEquals("Turno", prefs.get(ModoCuadrillaStore.KEY))
    }

    @Test
    fun ordersAreShownHighestPriorityFirst() {
        routes.on(
            "GET",
            "/api/cuadrillas/mis-ordenes",
            MockResponse().setBody(
                """{"data":{"items":[${orderJson(id = ORDER_2, prioridad = "Baja")},${orderJson(id = ORDER_1, prioridad = "Alta")}]},"meta":{}}"""
            ),
        )

        val ui = viewModel().ui.awaitValue { !it.loading }

        assertEquals(listOf(ORDER_1, ORDER_2), ui.orders.map { it.id })
    }

    @Test
    fun reassignedOrderIsFlaggedForTheGlanceStatus() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", problem(403, "Esta orden ya no es de tu cuadrilla."))

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Orders && it.message != null }
        assertTrue(ui.ordenQuitada)
        assertEquals("Esta orden ya no es de tu cuadrilla.", ui.message)
        assertEquals(Vistazo.Reasignada, Vistazo.de(ui))

        vm.dismissMessage()
        assertNull(vm.ui.value.message)
        assertFalse(vm.ui.value.ordenQuitada)
    }

    @Test
    fun closedOrderOnSubmitIsFlaggedAsRemoved() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", MockResponse().setBody("""{"data":${orderJson()},"meta":{}}"""))
        routes.on("POST", "/api/cuadrillas/ordenes/$ORDER_1/ejecutar", problem(409, "La orden ya está cerrada."))

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())
        vm.ui.awaitValue { it.detail?.loadingDetail == false }
        vm.startExecution()
        vm.selectResult(ExecutionResult.Observado)
        vm.submitExecution()

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Orders && it.message != null }
        assertTrue(ui.ordenQuitada)
        assertEquals("La orden ya está cerrada.", ui.message)
        assertTrue(ui.orders.isEmpty())
    }

    @Test
    fun queuedExecutionMessageIsNotAReassignment() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", MockResponse().setBody("""{"data":${orderJson()},"meta":{}}"""))
        routes.on("POST", "/api/cuadrillas/ordenes/$ORDER_1/ejecutar", MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST))

        val vm = viewModel()
        val loaded = vm.ui.awaitValue { !it.loading }
        vm.openOrder(loaded.orders.single())
        vm.startExecution()
        vm.selectResult(ExecutionResult.NoResuelto)
        vm.submitExecution()

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Orders && it.message != null && it.unsent.isNotEmpty() }
        assertFalse(ui.ordenQuitada)
        assertEquals(Vistazo.EnvioPendiente, Vistazo.de(ui.copy(loading = false)))
    }

    private fun ordersBody(vararg ids: String) =
        MockResponse().setBody("""{"data":{"items":[${ids.joinToString(",") { orderJson(id = it) }}]},"meta":{}}""")

    @Test
    fun aTappedAssignedOrderPushRefreshesAndOpensThatOrderInTheCurrentCrewMode() {
        // La primera carga todavía no trae la orden nueva; la del aviso, sí (se refresca antes de buscarla).
        routes.on("GET", "/api/cuadrillas/mis-ordenes", ordersBody(ORDER_1), ordersBody(ORDER_1, ORDER_2))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_2", MockResponse().setBody("""{"data":${orderJson(id = ORDER_2)},"meta":{}}"""))
        ModoCuadrillaStore(prefs).elegir(ModoCuadrilla.ManosLibres)

        val vm = viewModel()
        assertEquals(listOf(ORDER_1), vm.ui.awaitValue { !it.loading }.orders.map { it.id })
        router.open(NotificationTarget.OrdenAsignada(ORDER_2, INCIDENTE))

        val ui = vm.ui.awaitValue { it.pane == CuadrillaPane.Detail }
        assertEquals(ORDER_2, ui.detail!!.order.id)
        assertEquals(ModoCuadrilla.ManosLibres, ui.modo)
        assertEquals(ORDER_2, ui.orders[ui.focusedIndex].id)
        assertNull(ui.message)
        assertNull(router.target.value)
        assertEquals(2, routes.paths("GET").count { it.startsWith("/api/cuadrillas/mis-ordenes") })
    }

    @Test
    fun aTappedOrderThatIsNoLongerAssignedShowsAMessageAndStaysOnTheList() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", ordersBody(ORDER_1))
        router.open(NotificationTarget.OrdenAsignada(ORDER_2, INCIDENTE))

        val vm = viewModel()
        val ui = vm.ui.awaitValue { it.message != null }

        assertEquals(CuadrillaPane.Orders, ui.pane)
        assertEquals("Esa orden ya no está asignada a tu cuadrilla.", ui.message)
        assertTrue(ui.ordenQuitada)
        assertNull(ui.detail)
        assertEquals(listOf(ORDER_1), ui.orders.map { it.id })
        assertNull(router.target.value)
        assertTrue(routes.paths("GET").none { it.startsWith("/api/cuadrillas/ordenes/") })
    }

    @Test
    fun aTappedOrderIsOpenedOnlyOnce() {
        routes.on("GET", "/api/cuadrillas/mis-ordenes", ordersBody(ORDER_1))
        routes.on("GET", "/api/cuadrillas/ordenes/$ORDER_1", MockResponse().setBody("""{"data":${orderJson()},"meta":{}}"""))
        router.open(NotificationTarget.OrdenAsignada(ORDER_1, INCIDENTE))

        val vm = viewModel()
        vm.ui.awaitValue { it.pane == CuadrillaPane.Detail && it.detail?.loadingDetail == false }
        assertNull(router.target.value)
        vm.backToOrders()

        // Una pantalla nueva (rotación o vuelta al modo) con el mismo enrutador no vuelve a abrir la orden.
        val again = viewModel()
        val reloaded = again.ui.awaitValue { !it.loading }
        assertEquals(CuadrillaPane.Orders, reloaded.pane)
        assertEquals(CuadrillaPane.Orders, vm.ui.value.pane)
        assertNull(vm.ui.value.detail)
        assertEquals(1, routes.paths("GET").count { it.startsWith("/api/cuadrillas/ordenes/") })
    }

    private companion object {
        const val ORDER_1 = "11111111-2222-4333-8444-555555555555"
        const val ORDER_2 = "22222222-2222-4333-8444-555555555555"
        const val INCIDENTE = "0f8fad5b-d9cb-469f-a165-70867728950e"
    }
}
