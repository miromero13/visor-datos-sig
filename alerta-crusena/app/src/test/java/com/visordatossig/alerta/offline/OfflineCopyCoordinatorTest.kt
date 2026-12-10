package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MutableClock
import com.visordatossig.alerta.testing.cuenta
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.time.Instant

/** S32: la descarga se programa para toda cuenta con sesión; sin sesión se cancela y se borra la copia. */
class OfflineCopyCoordinatorTest {

    @get:Rule
    val temp = TemporaryFolder()

    private class RecordingScheduler : OfflineCopyScheduler {
        val calls = mutableListOf<String>()
        override fun schedule() { calls += "schedule" }
        override fun refreshNow() { calls += "refreshNow" }
        override fun cancel() { calls += "cancel" }
    }

    private lateinit var server: MockWebServer
    private lateinit var store: OfflineCopyStore
    private lateinit var sync: OfflineCopySync
    private val scheduler = RecordingScheduler()
    private val scope = CoroutineScope(Dispatchers.Unconfined)

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        store = OfflineCopyStore(temp.newFolder("copia"))
        sync = OfflineCopySync(
            apiRetrofit(server.url("/").toString(), OkHttpClient()).create(OfflineCopyApi::class.java),
            store,
            { GraphFileInfo(1) },
            MutableClock(Instant.parse("2026-12-09T15:00:00Z")),
            Dispatchers.Unconfined,
        )
    }

    @After
    fun tearDown() {
        scope.cancel()
        server.shutdown()
    }

    private fun session(vararg roles: String) = ApiSession("a", "r", null, cuenta(*roles))

    private fun storedCopy() {
        val bytes = "grafo".encodeToByteArray()
        val grafo = V39Cases.grafoVigente(bytes, 1)
        val file = store.newDownloadFile().apply { writeBytes(bytes) }
        store.commit(OfflineCopy(grafo, "2026-12-09T15:00:00Z", emptyList(), "2026-12-09T15:00:00Z", "2026-12-09T15:00:00Z"), file)
    }

    @Test
    fun aCitizenSessionAlsoSchedulesTheDownload() {
        val sessions = MemorySessionStore(session("Ciudadano"))

        OfflineCopyCoordinator(sessions, scheduler, sync).start(scope)

        assertEquals(listOf("schedule"), scheduler.calls)
    }

    @Test
    fun withoutASessionNothingIsScheduled() {
        OfflineCopyCoordinator(MemorySessionStore(null), scheduler, sync).start(scope)

        assertEquals(listOf("cancel"), scheduler.calls)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun aTeamSessionSchedulesItOnce() {
        val sessions = MemorySessionStore(session("Ciudadano", "Cuadrilla"))

        OfflineCopyCoordinator(sessions, scheduler, sync).start(scope)
        sessions.save(session("Ciudadano", "Cuadrilla").copy(accessToken = "renovado"))

        assertEquals(listOf("schedule"), scheduler.calls)
    }

    @Test
    fun signingOutCancelsAndDeletesTheCopy() {
        storedCopy()
        val sessions = MemorySessionStore(session("Validador"))
        OfflineCopyCoordinator(sessions, scheduler, sync).start(scope)

        sessions.clear()

        assertEquals(listOf("schedule", "cancel"), scheduler.calls)
        assertNull(store.current())
    }

    @Test
    fun losingTheTeamRoleKeepsTheCopy() {
        storedCopy()
        val sessions = MemorySessionStore(session("Ciudadano", "Cuadrilla"))
        OfflineCopyCoordinator(sessions, scheduler, sync).start(scope)

        sessions.save(session("Ciudadano"))

        assertEquals(listOf("schedule"), scheduler.calls)
        assertNotNull(store.current())
    }
}
