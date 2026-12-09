package com.visordatossig.alerta.cuadrilla

import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.testing.FakePendingExecutionDao
import com.visordatossig.alerta.testing.formParts
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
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
import java.io.File
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset

/**
 * E7 / PT-27: órdenes propias de cuadrilla, ejecución con foto/GPS y cola sin conexión con una sola clave de
 * idempotencia por ejecución (aceptación: «Una ejecución sin conexión se envía al reconectar, una sola vez.»).
 */
class ExecutionQueueTest {

    @get:Rule
    val temp = TemporaryFolder()

    private lateinit var server: MockWebServer
    private lateinit var dao: FakePendingExecutionDao
    private lateinit var sender: ExecutionSender
    private lateinit var repository: CuadrillaRepository
    private var scheduled = 0
    private val keys = ArrayDeque(listOf("exec-key-1", "exec-key-2"))
    private val clock = Clock.fixed(Instant.parse("2026-12-09T14:30:00Z"), ZoneOffset.ofHours(-4))

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        val api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(CuadrillasApi::class.java)
        dao = FakePendingExecutionDao()
        sender = ExecutionSender(dao, api, clock)
        repository = CuadrillaRepository(
            dao = dao,
            sender = sender,
            api = api,
            scheduler = ExecutionScheduler { scheduled++ },
            clock = clock,
            newKey = { keys.removeFirst() },
        )
    }

    @After
    fun tearDown() = server.shutdown()

    private fun orderJson(id: String = ORDER_ID, estado: String = "Asignada", prioridad: String = "Alta") = """
        {
          "id": "$id",
          "tipo": "Correctiva",
          "estado": "$estado",
          "prioridad": "$prioridad",
          "indicaciones": "Destapar boca de tormenta",
          "fechaAsignacion": "2026-12-09T12:00:00Z",
          "incidente": {
            "id": "inc-1",
            "codigoSeguimiento": "AC-2026-0001",
            "idTipo": 2,
            "tipo": "Sumidero tapado",
            "categoria": "AguaDrenaje",
            "estado": "Validado",
            "lat": -17.7833,
            "lon": -63.1821,
            "descripcion": "Rejilla obstruida"
          },
          "tramosAfectados": [101, 102],
          "tramosSugeridos": [101]
        }
    """.trimIndent()

    private fun executionResponse(code: Int = 201, resultado: String = "Resuelto", ordenEstado: String = "Completada", replayed: Boolean = false) =
        MockResponse().setResponseCode(code).apply {
            if (replayed) setHeader("Idempotent-Replayed", "true")
            setBody(
                """
                {
                  "data": {
                    "ejecucion": {
                      "id": "ej-1",
                      "idOrden": "$ORDER_ID",
                      "resultado": "$resultado",
                      "observacion": "Limpio",
                      "lat": -17.7833,
                      "lon": -63.1821,
                      "fechaDispositivo": "2026-12-09T10:30:00-04:00",
                      "fechaRecepcion": "2026-12-09T14:30:05Z",
                      "tieneFoto": true,
                      "fotoUrl": "/api/cuadrillas/ejecuciones/ej-1/foto"
                    },
                    "orden": ${orderJson(estado = ordenEstado)}
                  },
                  "meta": {}
                }
                """.trimIndent()
            )
        }

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    private fun photoFile(): File = File(temp.root, "evidencia.jpg").apply { writeBytes(byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte())) }

    @Test
    fun myOrdersFetchesOnlyTheCrewsOrdersAndHandles403And404OnForeignOrder() = runTest {
        server.enqueue(MockResponse().setBody("""{"data":{"items":[${orderJson()}]},"meta":{}}"""))
        server.enqueue(problem(404, "La orden no existe."))
        server.enqueue(problem(403, "Tu cuenta no tiene permiso para hacer esto."))

        val list = (repository.myOrders() as ApiResult.Ok).data
        assertEquals(1, list.size)
        assertEquals(ORDER_ID, list.single().id)
        assertEquals("Sumidero tapado", list.single().incidente?.tipo)
        assertEquals("GET /api/cuadrillas/mis-ordenes", server.takeRequest().let { "${it.method} ${it.path}" })

        val foreign404 = repository.orderDetail("otra-orden")
        assertEquals(ApiResult.Problem(404, "La orden no existe."), foreign404)
        assertEquals("GET /api/cuadrillas/ordenes/otra-orden", server.takeRequest().let { "${it.method} ${it.path}" })

        val foreign403 = repository.orderDetail("otra-orden-2")
        assertEquals(ApiResult.Problem(403, "Tu cuenta no tiene permiso para hacer esto."), foreign403)
    }

    @Test
    fun executingOnlineSendsMultipartWithIdempotencyKeyPhotoGpsAndOffsetTimestamp() = runTest {
        server.enqueue(executionResponse())
        val photo = photoFile()

        val outcome = repository.submitExecution(
            ExecutionDraft(
                idOrden = ORDER_ID,
                ordenResumen = "Sumidero tapado · AC-2026-0001",
                resultado = ExecutionResult.Resuelto,
                observacion = "  Se despejó la rejilla  ",
                lat = -17.7833,
                lon = -63.1821,
                fotoPath = photo.path,
            )
        )

        assertTrue(outcome is ExecutionSubmitOutcome.Sent)
        assertEquals("Completada", (outcome as ExecutionSubmitOutcome.Sent).orden.estado)
        assertFalse("La foto local se borra al confirmarse el envío", photo.exists())
        assertEquals(0, scheduled)

        val request = server.takeRequest()
        assertEquals("POST /api/cuadrillas/ordenes/$ORDER_ID/ejecutar", "${request.method} ${request.path}")
        assertEquals("exec-key-1", request.getHeader("Idempotency-Key"))
        val parts = request.formParts()
        assertEquals("Resuelto", parts["resultado"]?.text)
        assertEquals("Se despejó la rejilla", parts["observacion"]?.text)
        assertEquals("-17.7833000", parts["lat"]?.text)
        assertEquals("-63.1821000", parts["lon"]?.text)
        assertEquals("2026-12-09T10:30:00-04:00", parts["fechaDispositivo"]?.text)
        assertNotNull(parts["foto"])
        assertEquals(QueueState.SENT, dao.get("exec-key-1")?.estado)
        assertNull(dao.get("exec-key-1")?.fotoPath)
    }

    @Test
    fun offlineExecutionRetriesOnReconnectWithTheSameIdempotencyKeyAndSendsOnlyOnce() = runTest {
        // Simula corte al esperar respuesta (peor caso: el servidor pudo haberla recibido).
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST))
        val photo = photoFile()

        val first = repository.submitExecution(
            ExecutionDraft(
                idOrden = ORDER_ID,
                ordenResumen = "Sumidero tapado",
                resultado = ExecutionResult.Resuelto,
                observacion = "Sin señal en el sitio",
                lat = -17.7833,
                lon = -63.1821,
                fotoPath = photo.path,
            )
        )

        assertTrue(first is ExecutionSubmitOutcome.Queued)
        assertEquals(1, scheduled)
        assertEquals(QueueState.PENDING, dao.get("exec-key-1")?.estado)
        assertTrue("La foto sigue guardada hasta confirmarse", photo.exists())

        val req1 = server.takeRequest()
        assertEquals("exec-key-1", req1.getHeader("Idempotency-Key"))

        // Reconexión: la API devuelve 200 Idempotent-Replayed -> se marca SENT y no vuelve a enviarse.
        server.enqueue(executionResponse(code = 200, replayed = true))
        assertTrue(sender.flush())
        val req2 = server.takeRequest()
        assertEquals("exec-key-1", req2.getHeader("Idempotency-Key"))
        assertEquals(req1.formParts()["fechaDispositivo"]?.text, req2.formParts()["fechaDispositivo"]?.text)
        assertEquals(QueueState.SENT, dao.get("exec-key-1")?.estado)
        assertFalse(photo.exists())

        // Siguiente pasada no envía nada (una sola vez).
        assertTrue(sender.flush())
        assertEquals(2, server.requestCount)
    }

    @Test
    fun foreignOrder404OrClosedOrder409IsNeverRetried() = runTest {
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AFTER_REQUEST))

        val queued = repository.submitExecution(
            ExecutionDraft(ORDER_ID, "Orden", ExecutionResult.Observado, "No corresponde", null, null, null)
        )
        assertTrue(queued is ExecutionSubmitOutcome.Queued)
        server.takeRequest()

        // Al reconectar la API responde 404 (p. ej. reasignada mientras estaba sin señal): marca REJECTED y no reintenta.
        server.enqueue(problem(404, "La orden no existe."))
        assertTrue(sender.flush())
        val row = dao.get("exec-key-1")!!
        assertEquals(QueueState.REJECTED, row.estado)
        assertEquals("La orden no existe.", row.ultimoError)

        // Otra pasada no vuelve a enviarla.
        assertTrue(sender.flush())
        assertEquals(2, server.requestCount)
    }

    @Test
    fun online404Or409RejectsImmediatelyAndDoesNotLeaveStalePendingRow() = runTest {
        server.enqueue(problem(409, "La orden ya está Completada: no admite más ejecuciones."))

        val outcome = repository.submitExecution(
            ExecutionDraft(ORDER_ID, "Orden", ExecutionResult.NoResuelto, "Cerrada", null, null, null)
        )

        assertEquals(
            ExecutionSubmitOutcome.Rejected(409, "La orden ya está Completada: no admite más ejecuciones."),
            outcome,
        )
        assertNull(dao.get("exec-key-1"))
        assertEquals(0, scheduled)
    }

    @Test
    fun longObservationIsRejectedLocallyBeforeCallingTheApi() = runTest {
        val outcome = repository.submitExecution(
            ExecutionDraft(ORDER_ID, "Orden", ExecutionResult.Observado, "x".repeat(501), null, null, null)
        )

        assertEquals(ExecutionSubmitOutcome.Rejected(400, CuadrillaMessages.OBSERVACION_LARGA), outcome)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun server503SchedulesRetryAndKeepsRowPending() = runTest {
        server.enqueue(problem(503, "Las órdenes de cuadrilla no están disponibles. Volvé a intentar en unos minutos."))

        val outcome = repository.submitExecution(
            ExecutionDraft(ORDER_ID, "Orden", ExecutionResult.Resuelto, null, null, null, null)
        )

        assertTrue(outcome is ExecutionSubmitOutcome.Queued)
        assertEquals(1, scheduled)
        assertEquals(QueueState.PENDING, dao.get("exec-key-1")?.estado)
        assertEquals(ApiMessages.NETWORK != (outcome as ExecutionSubmitOutcome.Queued).reason, true)
    }

    private companion object {
        const val ORDER_ID = "11111111-2222-4333-8444-555555555555"
    }
}
