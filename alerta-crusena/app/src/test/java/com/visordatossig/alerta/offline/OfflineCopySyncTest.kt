package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.LineaGeoJson
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.MutableClock
import com.visordatossig.alerta.testing.OfflineResponses
import com.visordatossig.alerta.testing.RoutingDispatcher
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.time.Instant

/** D43, PT-62, S32: copia sin conexión del grafo y de las restricciones vigentes para toda cuenta con sesión. */
class OfflineCopySyncTest {

    @get:Rule
    val temp = TemporaryFolder()

    private lateinit var server: MockWebServer
    private lateinit var routes: RoutingDispatcher
    private lateinit var dir: File
    private lateinit var store: OfflineCopyStore
    private val clock = MutableClock(Instant.parse("2026-12-09T15:00:00Z"))
    private var validator = GraphValidator { GraphFileInfo(formatVersion = 1) }

    private val graphA = "grafo de prueba A".encodeToByteArray()
    private val graphB = "grafo de prueba B, más largo".encodeToByteArray()
    private val metaA = meta(graphA, id = 7)
    private val metaB = meta(graphB, id = 8)

    @Before
    fun setUp() {
        routes = RoutingDispatcher()
        server = MockWebServer().apply { dispatcher = routes; start() }
        dir = temp.newFolder("ruteo-sin-conexion")
        store = OfflineCopyStore(dir)
    }

    @After
    fun tearDown() = server.shutdown()

    private fun sync() = OfflineCopySync(
        apiRetrofit(server.url("/").toString(), OkHttpClient()).create(OfflineCopyApi::class.java),
        store,
        { file -> validator.validate(file) },
        clock,
        Dispatchers.Unconfined,
    )

    private fun meta(bytes: ByteArray, id: Long) = V39Cases.grafoVigente(bytes, formatVersion = 1).copy(idArchivoGrafo = id)

    private fun restricciones(grafo: GrafoVigente, generadoEn: String, vararg r: RestriccionVigente) = RestriccionesVigentes(
        idArchivoGrafo = grafo.idArchivoGrafo,
        idInstantanea = grafo.idInstantanea,
        sha256 = grafo.sha256,
        desde = generadoEn,
        generadoEn = generadoEn,
        restricciones = r.toList(),
    )

    private val bloqueo = RestriccionVigente(60, "Bloqueo", null, "2026-12-09T14:00:00+00:00", null)
    private val penalizacion = RestriccionVigente(61, "Penalizacion", 2500, "2026-12-09T14:00:00+00:00", "2026-12-10T14:00:00+00:00")

    private fun serve(grafo: GrafoVigente, bytes: ByteArray, restr: RestriccionesVigentes, etag: String? = grafo.sha256) {
        routes.on("GET", "/api/grafo/vigente", OfflineResponses.metadata(grafo))
        routes.on("GET", "/api/grafo/vigente/archivo", OfflineResponses.file(bytes, etag))
        routes.on("GET", "/api/restricciones/vigentes", OfflineResponses.restrictions(restr))
    }

    /** Copia válida inicial (grafo A con un bloqueo) y pedidos registrados vaciados. */
    private fun initialCopy(): OfflineCopy {
        serve(metaA, graphA, restricciones(metaA, "2026-12-09T15:00:00+00:00", bloqueo))
        val result = runBlocking { sync().sync(signedIn = true) }
        assertTrue(result.toString(), result is OfflineSyncResult.Updated)
        val routesBefore = routes
        routes = RoutingDispatcher()
        server.dispatcher = routes
        assertEquals(3, routesBefore.requests.size)
        return store.current()!!
    }

    private fun assertKeptPrevious(previous: OfflineCopy) {
        assertEquals(previous, store.current())
        assertArrayEquals(graphA, store.graphFile(store.current()!!).readBytes())
        assertEquals(setOf(OfflineCopyStore.COPY_FILE, previous.graphFileName), dir.list()!!.toSet())
    }

    @Test
    fun withoutASessionNothingIsDownloaded() = runBlocking {
        serve(metaA, graphA, restricciones(metaA, "2026-12-09T15:00:00+00:00"))

        val result = sync().sync(signedIn = false)

        assertEquals(OfflineSyncResult.SignedOut, result)
        assertEquals(0, server.requestCount)
        assertNull(store.current())
        assertTrue(dir.list()!!.isEmpty())
    }

    /** S32: la ciudadanía también descarga el grafo y las restricciones (con su geometría) para calcular sin conexión. */
    @Test
    fun aCitizenAlsoDownloadsTheCopyWithTheBlockedGeometry() = runBlocking {
        val conLinea = bloqueo.copy(geometria = LineaGeoJson(coordinates = listOf(listOf(-63.2160, -17.7967), listOf(-63.2161, -17.7960))))
        serve(metaA, graphA, restricciones(metaA, "2026-12-09T15:00:00+00:00", conLinea, penalizacion))

        val result = sync().sync(signedIn = true)

        assertTrue(result.toString(), result is OfflineSyncResult.Updated)
        assertEquals(listOf(conLinea, penalizacion), store.current()!!.restricciones)
        assertEquals("/api/restricciones/vigentes?geometria=true", routes.paths("GET").last())
    }

    @Test
    fun aTeamAccountDownloadsTheGraphAndTheRestrictionsAndRecordsTheTimes() = runBlocking {
        val restr = restricciones(metaA, "2026-12-09T14:59:58.1234567+00:00", bloqueo, penalizacion)
        serve(metaA, graphA, restr)

        val result = sync().sync(signedIn = true)

        assertTrue(result.toString(), result is OfflineSyncResult.Updated && result.graphDownloaded)
        val copy = store.current()!!
        assertEquals(metaA, copy.grafo)
        assertEquals(listOf(bloqueo, penalizacion), copy.restricciones)
        assertEquals("2026-12-09T14:59:58.1234567+00:00", copy.restriccionesAl)
        assertEquals("2026-12-09T15:00:00Z", copy.grafoDescargadoEn)
        assertEquals("2026-12-09T15:00:00Z", copy.restriccionesDescargadasEn)
        assertArrayEquals(graphA, store.graphFile(copy).readBytes())
        assertEquals(listOf("/api/grafo/vigente", "/api/grafo/vigente/archivo", "/api/restricciones/vigentes?geometria=true"), routes.paths("GET"))
        assertEquals(setOf(OfflineCopyStore.COPY_FILE, "grafo-${metaA.sha256}.graph"), dir.list()!!.toSet())
    }

    @Test
    fun validadorAndAdministradorAlsoDownload() = runBlocking {
        serve(metaA, graphA, restricciones(metaA, "2026-12-09T15:00:00+00:00"))
        assertTrue(sync().sync(signedIn = true) is OfflineSyncResult.Updated)
        store.clear()
        assertTrue(sync().sync(signedIn = true) is OfflineSyncResult.Updated)
    }

    @Test
    fun theGraphFileIsDownloadedOnlyWhenItsChecksumChanged() = runBlocking {
        val previous = initialCopy()
        clock.now = Instant.parse("2026-12-09T15:30:00Z")
        routes.on("GET", "/api/grafo/vigente", OfflineResponses.metadata(metaA))
        routes.on("GET", "/api/restricciones/vigentes", OfflineResponses.restrictions(restricciones(metaA, "2026-12-09T15:30:00+00:00", penalizacion)))

        val result = sync().sync(signedIn = true)

        assertTrue(result.toString(), result is OfflineSyncResult.Updated && !result.graphDownloaded)
        assertEquals(listOf("/api/grafo/vigente", "/api/restricciones/vigentes?geometria=true"), routes.paths("GET"))
        val copy = store.current()!!
        assertEquals(previous.grafoDescargadoEn, copy.grafoDescargadoEn)
        assertEquals("2026-12-09T15:30:00Z", copy.restriccionesDescargadasEn)
        assertEquals("2026-12-09T15:30:00+00:00", copy.restriccionesAl)
        assertEquals(listOf(penalizacion), copy.restricciones)
        assertArrayEquals(graphA, store.graphFile(copy).readBytes())
    }

    @Test
    fun aNewChecksumDownloadsTheNewFileAndDropsTheOldOne() = runBlocking {
        initialCopy()
        clock.now = Instant.parse("2026-12-10T08:00:00Z")
        serve(metaB, graphB, restricciones(metaB, "2026-12-10T08:00:00+00:00"))

        val result = sync().sync(signedIn = true)

        assertTrue(result.toString(), result is OfflineSyncResult.Updated && result.graphDownloaded)
        val copy = store.current()!!
        assertEquals(metaB, copy.grafo)
        assertEquals("2026-12-10T08:00:00Z", copy.grafoDescargadoEn)
        assertArrayEquals(graphB, store.graphFile(copy).readBytes())
        assertEquals(setOf(OfflineCopyStore.COPY_FILE, "grafo-${metaB.sha256}.graph"), dir.list()!!.toSet())
    }

    @Test
    fun aChecksumMismatchKeepsThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        // Los metadatos anuncian B, pero llegan otros bytes del mismo tamaño.
        val wrong = graphB.copyOf().also { it[0] = (it[0] + 1).toByte() }
        serve(metaB, wrong, restricciones(metaB, "2026-12-10T08:00:00+00:00"))

        val result = sync().sync(signedIn = true)

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.CHECKSUM, retry = true), result)
        assertKeptPrevious(previous)
        assertEquals(listOf("/api/grafo/vigente", "/api/grafo/vigente/archivo"), routes.paths("GET"))
    }

    @Test
    fun aSizeMismatchKeepsThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaB, graphB + byteArrayOf(0), restricciones(metaB, "2026-12-10T08:00:00+00:00"))

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.CHECKSUM, retry = true), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun anEtagForAnotherFileKeepsThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaB, graphB, restricciones(metaB, "2026-12-10T08:00:00+00:00"), etag = metaA.sha256)

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.CHECKSUM, retry = true), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun aFileTheEngineRejectsKeepsThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaB, graphB, restricciones(metaB, "2026-12-10T08:00:00+00:00"))
        validator = GraphValidator { throw IllegalArgumentException("BadMagic") }

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.INVALID_GRAPH, retry = false), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun aFormatVersionOtherThanTheAnnouncedOneKeepsThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaB, graphB, restricciones(metaB, "2026-12-10T08:00:00+00:00"))
        validator = GraphValidator { GraphFileInfo(formatVersion = 2) }

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.INVALID_GRAPH, retry = false), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun restrictionsOfAnotherGraphKeepThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaB, graphB, restricciones(metaA, "2026-12-10T08:00:00+00:00", bloqueo))

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.CHANGED, retry = true), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun unreadableRestrictionsKeepThePreviousCopy() = runBlocking {
        val previous = initialCopy()
        serve(metaA, graphA, restricciones(metaA, "2026-12-10T08:00:00+00:00", bloqueo.copy(tipo = "Desvio")))

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.INVALID_RESTRICTIONS, retry = false), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun restrictionsUnavailableKeepThePreviousCopyAndRetry() = runBlocking {
        val previous = initialCopy()
        routes.on("GET", "/api/grafo/vigente", OfflineResponses.metadata(metaB))
        routes.on("GET", "/api/grafo/vigente/archivo", OfflineResponses.file(graphB, metaB.sha256))
        routes.on(
            "GET", "/api/restricciones/vigentes",
            MockResponse().setResponseCode(503).setBody(problemJson(503, "No se pudieron consultar las restricciones vigentes. Volvé a intentar en unos minutos.")),
        )

        assertEquals(
            OfflineSyncResult.Failed("No se pudieron consultar las restricciones vigentes. Volvé a intentar en unos minutos.", retry = true),
            sync().sync(signedIn = true),
        )
        assertKeptPrevious(previous)
    }

    @Test
    fun withoutConnectionTheCopyStaysAndTheSyncIsRetried() = runBlocking {
        val previous = initialCopy()
        server.shutdown()

        assertEquals(OfflineSyncResult.Failed(OfflineCopyMessages.NETWORK, retry = true), sync().sync(signedIn = true))
        assertKeptPrevious(previous)
    }

    @Test
    fun aForbiddenAccountIsNotRetried() = runBlocking {
        routes.on("GET", "/api/grafo/vigente", MockResponse().setResponseCode(403))

        assertEquals(OfflineSyncResult.Failed("Tu cuenta no tiene permiso para hacer esto.", retry = false), sync().sync(signedIn = true))
        assertNull(store.current())
    }

    @Test
    fun theStateShowsTheCopyAndTheLastError() = runBlocking {
        val previous = initialCopy()
        val sync = sync()
        assertEquals(OfflineCopyState(copy = previous), sync.state.value)
        server.shutdown()

        sync.sync(signedIn = true)

        assertEquals(OfflineCopyState(copy = previous, running = false, lastError = OfflineCopyMessages.NETWORK), sync.state.value)
    }

    @Test
    fun clearRemovesTheCopy() = runBlocking {
        initialCopy()
        val sync = sync()

        sync.clear()

        assertNull(store.current())
        assertTrue(dir.list()!!.isEmpty())
        assertEquals(OfflineCopyState(), sync.state.value)
    }
}
