package com.visordatossig.alerta.ui.validador

import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.report.CatalogRepository
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.awaitValue
import com.visordatossig.alerta.validador.ValidadorRepository
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** PT-47: tocar el aviso «Nuevo reporte para revisar» abre ese reporte en el modo Validador. */
class ValidadorViewModelTest {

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

    private fun viewModel(): ValidadorViewModel {
        val api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java)
        return ValidadorViewModel(ValidadorRepository(api), CatalogRepository(api), router)
    }

    @Test
    fun aTappedPendingReportNoticeOpensItsDetail() {
        router.open(NotificationTarget.ReportePendiente(ID))

        val detail = viewModel().detail.awaitValue { it != null && !it.loading }!!

        assertEquals(ID, detail.id)
        assertTrue(routes.paths("GET").contains("/api/incidentes/$ID"))
        assertNull(router.target.value)
    }

    @Test
    fun aNearbyNoticeIsLeftForTheCitizenMode() {
        val target = NotificationTarget.IncidenteCerca(ID)
        router.open(target)

        val vm = viewModel()

        assertNull(vm.detail.value)
        assertEquals(target, router.target.value)
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
    }
}
