package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.HostEngine
import com.visordatossig.alerta.testing.MutableClock
import com.visordatossig.alerta.testing.OfflineResponses
import com.visordatossig.alerta.testing.RoutingDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.junit.runners.Parameterized
import java.time.Instant

/**
 * V39 (Etapa 7, D43) en la JVM: el grafo y las restricciones de cada caso pasan por la descarga real (metadatos, archivo
 * con suma y `ETag`, lectura con el motor, restricciones en ISO 8601) y la ruta calculada «sin conexión» con
 * alerta-core por UniFFI es la misma que daría `POST /api/rutas` con el mismo grafo y las mismas restricciones.
 */
@RunWith(Parameterized::class)
class OfflineRouteEquivalenceTest(private val case: V39Case) {

    companion object {
        @JvmStatic
        @Parameterized.Parameters(name = "{0}")
        fun cases(): List<V39Case> = V39Cases.load(HostEngine.fixtureNames()) { HostEngine.fixture(it) }
    }

    @get:Rule
    val temp = TemporaryFolder()

    private lateinit var server: MockWebServer

    @Before
    fun setUp() {
        HostEngine.assume()
        val routes = RoutingDispatcher()
        routes.on("GET", "/api/grafo/vigente", OfflineResponses.metadata(case.grafo))
        routes.on("GET", "/api/grafo/vigente/archivo", OfflineResponses.file(case.graphBytes, case.grafo.sha256))
        routes.on("GET", "/api/restricciones/vigentes", OfflineResponses.restrictions(case.restricciones))
        server = MockWebServer().apply { dispatcher = routes; start() }
    }

    @After
    fun tearDown() {
        if (::server.isInitialized) server.shutdown()
    }

    @Test
    fun theOfflineRouteEqualsTheApiRoute() = runBlocking {
        val store = OfflineCopyStore(temp.newFolder("copia"))
        val clock = MutableClock(Instant.parse("2026-12-09T15:00:00Z"))
        val sync = OfflineCopySync(
            apiRetrofit(server.url("/").toString(), OkHttpClient()).create(OfflineCopyApi::class.java),
            store,
            AlertaCoreGraphValidator,
            clock,
            Dispatchers.Unconfined,
        )
        assertTrue(sync.sync(listOf("Cuadrilla")) is OfflineSyncResult.Updated)
        server.shutdown() // modo avión: de acá en más, sin red

        clock.now = Instant.ofEpochSecond(case.t)
        val result = AlertaCoreOfflineRouter(store, clock, OfflineRouteOptions(case.maxSnapCm), Dispatchers.Unconfined)
            .route(case.origin, case.destination)

        assertEquals(case.toString(), OfflineRouteResult.Computed(case.api), result)
    }

    @Test
    fun casesCoverABlockAndAPenalty() {
        val all = cases()
        assertEquals(10, all.size)
        assertTrue(all.any { c -> c.restricciones.restricciones.any { it.tipo == "Bloqueo" } })
        assertTrue(all.any { c -> c.restricciones.restricciones.any { it.tipo == "Penalizacion" } })
    }
}
