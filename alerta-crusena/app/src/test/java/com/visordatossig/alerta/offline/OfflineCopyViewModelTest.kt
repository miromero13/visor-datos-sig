package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MutableClock
import com.visordatossig.alerta.testing.OfflineResponses
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.cuenta
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.time.Instant

/** «Actualizar ahora»: descarga ya; sin señal queda programada para cuando vuelva. */
class OfflineCopyViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    @get:Rule
    val temp = TemporaryFolder()

    private class RecordingScheduler : OfflineCopyScheduler {
        val calls = mutableListOf<String>()
        override fun schedule() { calls += "schedule" }
        override fun refreshNow() { calls += "refreshNow" }
        override fun cancel() { calls += "cancel" }
    }

    private lateinit var server: MockWebServer
    private val routes = RoutingDispatcher()
    private val scheduler = RecordingScheduler()

    @Before
    fun setUp() {
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(): Pair<OfflineCopyViewModel, OfflineCopyStore> {
        val store = OfflineCopyStore(temp.newFolder())
        val sync = OfflineCopySync(
            apiRetrofit(server.url("/").toString(), OkHttpClient()).create(OfflineCopyApi::class.java),
            store, { GraphFileInfo(1) }, MutableClock(Instant.parse("2026-12-09T15:00:00Z")), Dispatchers.Unconfined,
        )
        return OfflineCopyViewModel(sync, MemorySessionStore(ApiSession("a", "r", null, cuenta("Cuadrilla"))), scheduler) to store
    }

    @Test
    fun refreshNowDownloadsTheCopy() = runBlocking {
        val bytes = "grafo".encodeToByteArray()
        val grafo = V39Cases.grafoVigente(bytes, 1)
        routes.on("GET", "/api/grafo/vigente", OfflineResponses.metadata(grafo))
        routes.on("GET", "/api/grafo/vigente/archivo", OfflineResponses.file(bytes, grafo.sha256))
        routes.on("GET", "/api/restricciones/vigentes", OfflineResponses.restrictions(RestriccionesVigentes(7, 3, grafo.sha256, null, "2026-12-09T15:00:00+00:00")))
        val (vm, store) = viewModel()

        vm.refreshNow().join()

        assertNotNull(store.current())
        assertEquals(store.current(), vm.state.value.copy)
        assertEquals(emptyList<String>(), scheduler.calls)
    }

    @Test
    fun withoutSignalTheRefreshIsScheduledForLater() = runBlocking {
        server.shutdown()
        val (vm, _) = viewModel()

        vm.refreshNow().join()

        assertEquals(listOf("refreshNow"), scheduler.calls)
        assertEquals(OfflineCopyMessages.NETWORK, vm.state.value.lastError)
    }
}
