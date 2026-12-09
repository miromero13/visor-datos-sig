package com.visordatossig.alerta.report

import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.FakePendingReportDao
import com.visordatossig.alerta.testing.formParts
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset
import java.util.Locale
import java.util.concurrent.TimeUnit

/** PT-23: reporte multipart, cola sin conexión en Room y envío idempotente (backend/docs/incidentes.md). */
class ReportQueueTest {

    @get:Rule
    val temp = TemporaryFolder()

    private lateinit var server: MockWebServer
    private lateinit var dao: FakePendingReportDao
    private lateinit var repository: ReportRepository
    private lateinit var sender: ReportSender
    private var scheduled = 0
    private var keys = 0
    private val clock = Clock.fixed(Instant.parse("2026-12-09T15:00:00Z"), ZoneOffset.UTC)

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        dao = FakePendingReportDao()
        val client = OkHttpClient.Builder().readTimeout(5, TimeUnit.SECONDS).build()
        val api = apiRetrofit(server.url("/").toString(), client).create(IncidentesApi::class.java)
        sender = ReportSender(dao, api, clock)
        repository = ReportRepository(dao, sender, api, { scheduled++ }, clock) { "clave-${++keys}" }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun created(codigo: String = "AC-7K2QM-4ZD9X") = MockResponse().setResponseCode(201).setBody(
        """{"data":{"id":"5f0e2b8e-0000-4000-8000-000000000001","codigoSeguimiento":"$codigo","estado":"Pendiente",""" +
            """"idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje","fechaReporte":"2026-12-09T15:00:00+00:00","tieneFoto":true},"meta":{}}"""
    )

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    private fun photo(bytes: ByteArray = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 1, 2, 3)): File =
        temp.newFile("foto.jpg").apply { writeBytes(bytes) }

    private fun draft(fotoPath: String? = null, descripcion: String? = "  El agua cubre los dos carriles, señor  ") =
        ReportDraft(idTipo = 1, tipoNombre = "Calle anegada", lat = -17.7834123, lon = -63.1821456, descripcion = descripcion, fotoPath = fotoPath)

    @Test
    fun submitSendsMultipartWithIdempotencyKeyAndReturnsTheTrackingCode() = runTest {
        val foto = photo()
        server.enqueue(created())

        val outcome = repository.submit(draft(fotoPath = foto.path))

        assertEquals(SubmitOutcome.Sent("AC-7K2QM-4ZD9X"), outcome)
        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/incidentes", request.path)
        assertEquals("clave-1", request.getHeader("Idempotency-Key"))
        val parts = request.formParts()
        assertEquals(setOf("idTipo", "lat", "lon", "descripcion", "foto"), parts.keys)
        assertEquals("1", parts.getValue("idTipo").text)
        assertEquals("-17.7834123", parts.getValue("lat").text)
        assertEquals("-63.1821456", parts.getValue("lon").text)
        assertEquals("El agua cubre los dos carriles, señor", parts.getValue("descripcion").text)
        assertEquals("image/jpeg", parts.getValue("foto").contentType)
        assertEquals("reporte.jpg", parts.getValue("foto").filename)
        assertArrayEquals(byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 1, 2, 3), parts.getValue("foto").bytes)

        val row = dao.all().single()
        assertEquals(QueueState.SENT, row.estado)
        assertEquals("AC-7K2QM-4ZD9X", row.codigoSeguimiento)
        assertEquals("5f0e2b8e-0000-4000-8000-000000000001", row.idIncidente)
        assertNull(row.fotoPath)
        assertFalse("la foto local se borra al confirmarse", foto.exists())
        assertEquals(0, scheduled)
        assertTrue(repository.unsent.first().isEmpty())
    }

    @Test
    fun withoutPhotoOrDescriptionOnlyTheRequiredPartsTravel() = runTest {
        server.enqueue(created())

        repository.submit(draft(descripcion = "   "))

        assertEquals(setOf("idTipo", "lat", "lon"), server.takeRequest().formParts().keys)
    }

    @Test
    fun coordinatesUseADotDecimalSeparatorWhateverTheLocale() = runTest {
        val previous = Locale.getDefault()
        Locale.setDefault(Locale.GERMANY)
        try {
            server.enqueue(created())
            repository.submit(draft())
            val parts = server.takeRequest().formParts()
            assertEquals("-17.7834123", parts.getValue("lat").text)
        } finally {
            Locale.setDefault(previous)
        }
    }

    @Test
    fun offlineReportStaysQueuedWithItsPhotoAndIsScheduled() = runTest {
        val foto = photo()
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        val outcome = repository.submit(draft(fotoPath = foto.path))

        assertEquals(SubmitOutcome.Queued(ApiMessages.NETWORK), outcome)
        val row = dao.all().single()
        assertEquals(QueueState.PENDING, row.estado)
        assertEquals(1, row.intentos)
        assertEquals(ApiMessages.NETWORK, row.ultimoError)
        assertEquals(foto.path, row.fotoPath)
        assertTrue(foto.exists())
        assertEquals(1, scheduled)
        assertEquals(listOf(row), repository.unsent.first())
    }

    @Test
    fun retryReusesTheSameIdempotencyKeyAndAConfirmedReportIsNeverSentAgain() = runTest {
        server.enqueue(problem(503, "Los incidentes no están disponibles. Volvé a intentar en unos minutos."))
        server.enqueue(created("AC-AAAAA-BBBBB"))

        val first = repository.submit(draft())
        assertEquals(SubmitOutcome.Queued("Los incidentes no están disponibles. Volvé a intentar en unos minutos."), first)

        assertTrue(sender.flush())
        assertTrue("sin nada pendiente, no se envía de nuevo", sender.flush())

        assertEquals(2, server.requestCount)
        assertEquals("clave-1", server.takeRequest().getHeader("Idempotency-Key"))
        assertEquals("clave-1", server.takeRequest().getHeader("Idempotency-Key"))
        val row = dao.all().single()
        assertEquals(QueueState.SENT, row.estado)
        assertEquals("AC-AAAAA-BBBBB", row.codigoSeguimiento)
        assertEquals(2, row.intentos)
    }

    @Test
    fun rateLimitAndExpiredSessionAreRetriedLater() = runTest {
        server.enqueue(problem(429, "Too many"))
        repository.submit(draft())
        server.enqueue(MockResponse().setResponseCode(401))

        assertFalse(sender.flush())

        val row = dao.all().single()
        assertEquals(QueueState.PENDING, row.estado)
        assertEquals(2, row.intentos)
        assertEquals(ApiMessages.UNAUTHORIZED, row.ultimoError)
    }

    @Test
    fun aRejectedSubmissionKeepsNothingInTheQueueSoTheFormCanBeFixed() = runTest {
        val foto = photo()
        server.enqueue(problem(400, "Elegí un tipo de incidente del catálogo."))

        val outcome = repository.submit(draft(fotoPath = foto.path))

        assertEquals(SubmitOutcome.Rejected("Elegí un tipo de incidente del catálogo."), outcome)
        assertTrue(dao.all().isEmpty())
        assertTrue("la foto sigue en el formulario", foto.exists())
        assertEquals(0, scheduled)
    }

    @Test
    fun aQueuedReportRejectedLaterIsMarkedAndNotRetried() = runTest {
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        repository.submit(draft())
        server.enqueue(problem(400, "La foto debe ser una imagen JPEG, PNG o WebP."))

        assertTrue(sender.flush())
        assertTrue(sender.flush())

        assertEquals(2, server.requestCount)
        val row = dao.all().single()
        assertEquals(QueueState.REJECTED, row.estado)
        assertEquals("La foto debe ser una imagen JPEG, PNG o WebP.", row.ultimoError)
        assertEquals(listOf(row), repository.unsent.first())
    }

    @Test
    fun tooLongDescriptionIsRejectedLocallyWithoutTouchingTheQueue() = runTest {
        val outcome = repository.submit(draft(descripcion = "a".repeat(501)))

        assertEquals(SubmitOutcome.Rejected("La descripción puede tener hasta 500 caracteres."), outcome)
        assertEquals(0, server.requestCount)
        assertTrue(dao.all().isEmpty())
    }

    @Test
    fun discardRemovesAnUnsentReportAndItsPhotoButNeverAConfirmedOne() = runTest {
        val foto = photo()
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        repository.submit(draft(fotoPath = foto.path))

        repository.discard(dao.all().single())

        assertTrue(dao.all().isEmpty())
        assertFalse(foto.exists())

        server.enqueue(created())
        repository.submit(draft())
        val sent = dao.all().single()
        repository.discard(sent)
        assertEquals(listOf(sent), dao.all())
    }

    @Test
    fun flushSendsOldestFirstAndStopsOnNetworkLoss() = runTest {
        repeat(3) {
            server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
            repository.submit(draft())
        }
        val before = server.requestCount
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertFalse(repository.retryNow())

        assertEquals("sin red no se insiste con las demás", before + 1, server.requestCount)
        assertEquals(4, scheduled)
    }

    @Test
    fun mineReadsOwnReportsWithTheirStates() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"data":{"items":[{"id":"a","codigoSeguimiento":"AC-1","idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje",""" +
                    """"estado":"Derivado","lat":-17.7,"lon":-63.1,"descripcion":null,"tieneFoto":false,"fechaReporte":"2026-12-09T15:00:00+00:00",""" +
                    """"vigenteHasta":null,"derivadoA":{"idEntidad":3,"nombre":"Entidad X","etiqueta":"Derivado a Entidad X","canalOficialUrl":"https://x.example","canalOficialTexto":null,"verificado":true}},""" +
                    """{"id":"b","codigoSeguimiento":"AC-2","idTipo":6,"tipo":"Bache","estado":"Pendiente","fechaReporte":"2026-12-08T15:00:00+00:00"}]},"meta":{}}"""
            )
        )

        val result = repository.mine()

        assertEquals("/api/incidentes/mios", server.takeRequest().path)
        val items = (result as com.visordatossig.alerta.network.ApiResult.Ok).data
        assertEquals(listOf("AC-1", "AC-2"), items.map { it.codigoSeguimiento })
        assertEquals("Derivado a Entidad X", estadoCiudadano(items[0].estado, items[0].derivadoA).titulo)
        assertEquals("Mirá su canal oficial.", estadoCiudadano(items[0].estado, items[0].derivadoA).detalle)
        assertEquals("Tu reporte lo revisa una persona antes de publicarse.", estadoCiudadano(items[1].estado).detalle)
    }
}
