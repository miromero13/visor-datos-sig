package com.visordatossig.alerta.ui.report

import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.report.ReportRepository
import com.visordatossig.alerta.report.ReportSender
import com.visordatossig.alerta.testing.FakePendingReportDao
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

/** «Mis reportes» (PT-23) abierto desde el aviso «Cambio de estado de tu reporte» (T29, `tipo = CambioEstadoReporte`). */
class MyReportsViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(): MyReportsViewModel {
        val api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java)
        val dao = FakePendingReportDao()
        return MyReportsViewModel(ReportRepository(dao, ReportSender(dao, api), api, {}))
    }

    private fun mios(vararg ids: String) = MockResponse().setBody(
        """{"data":{"items":[""" + ids.joinToString(",") { id ->
            """{"id":"$id","codigoSeguimiento":"AC-${id.take(5)}-00000","tipo":"Calle anegada","estado":"Validado","fechaReporte":"2026-12-09T15:00:00+00:00"}"""
        } + """]},"meta":{}}"""
    )

    @Test
    fun withoutANoticeNothingIsHighlighted() {
        routes.on("GET", "/api/incidentes/mios", mios(OTHER, ID))

        val ui = viewModel().ui.awaitValue { !it.loading }

        assertEquals(listOf(OTHER, ID), ui.items.map { it.id })
        assertNull(ui.highlightId)
        assertNull(ui.notice)
    }

    @Test
    fun theReportOfTheNoticeIsReloadedAndHighlighted() {
        routes.on("GET", "/api/incidentes/mios", mios(OTHER), mios(OTHER, ID))
        val vm = viewModel()
        vm.ui.awaitValue { !it.loading }

        vm.focus(ID)

        val ui = vm.ui.awaitValue { !it.loading && it.items.size == 2 }
        assertEquals(ID, ui.highlightId)
        assertEquals(1, ui.highlightIndex)
        assertNull(ui.notice)
        assertEquals(2, routes.paths("GET").count { it == "/api/incidentes/mios" })
    }

    @Test
    fun aReportThatIsNotInTheListIsExplained() {
        routes.on("GET", "/api/incidentes/mios", mios(OTHER))
        val vm = viewModel()

        vm.focus(ID)

        val ui = vm.ui.awaitValue { !it.loading && it.notice != null }
        assertEquals(MyReportsMessages.NOT_FOUND, ui.notice)
        assertNull(ui.highlightIndex)
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
        const val OTHER = "22222222-2222-4222-8222-222222222222"
    }
}
