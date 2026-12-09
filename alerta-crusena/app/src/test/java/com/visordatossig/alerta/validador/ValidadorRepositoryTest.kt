package com.visordatossig.alerta.validador

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.network.ValidarRequest
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test

/** PT-25: bandeja, detalle con foto y acciones del modo Validador (backend/docs/incidentes.md). */
class ValidadorRepositoryTest {

    private lateinit var server: MockWebServer
    private lateinit var repository: ValidadorRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        repository = ValidadorRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    private fun incidente(estado: String = "Pendiente", id: String = "11111111-1111-4111-8111-111111111111") =
        """{"id":"$id","codigoSeguimiento":"AC-7K2QM-4ZD9X","idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje",""" +
            """"restriccionRuteo":"Bloqueo","estado":"$estado","lat":-17.78,"lon":-63.18,"descripcion":"Agua en los dos carriles","origen":"Ciudadano",""" +
            """"tieneFoto":true,"fotoUrl":"/api/incidentes/$id/foto","fechaReporte":"2026-12-09T15:00:00+00:00","fechaValidacion":null,""" +
            """"vigenteHasta":null,"derivadoA":null,"fechaDerivacion":null,"ultimaEvidenciaEn":null,"idIncidenteFusion":null,"fechaCierre":null}"""

    private fun accion(estado: String) = MockResponse().setBody("""{"data":{"incidente":${incidente(estado)},"restricciones":[]},"meta":{}}""")

    private val calleAnegada = TipoIncidente(1, "CalleAnegada", "Calle anegada", "Bloqueo", 6, false, false)
    private val calleBloqueada = TipoIncidente(5, "CalleBloqueada", "Calle bloqueada", "Bloqueo", 24, true, false)

    @Test
    fun inboxListsPendingByDefaultAndActiveOnRequest() = runTest {
        server.enqueue(MockResponse().setBody("""{"data":{"items":[${incidente()}],"total":1,"page":1,"pageSize":100,"restriccionesSinRemapear":2},"meta":{}}"""))
        server.enqueue(MockResponse().setBody("""{"data":{"items":[],"total":0,"page":1,"pageSize":100,"restriccionesSinRemapear":null},"meta":{}}"""))

        val pendientes = repository.inbox(Bandeja.Pendientes) as ApiResult.Ok
        repository.inbox(Bandeja.Activos)

        assertEquals("/api/incidentes?estado=Pendiente&page=1&pageSize=100", server.takeRequest().path)
        assertEquals("/api/incidentes?estado=Validado%2CDerivado&page=1&pageSize=100", server.takeRequest().path)
        assertEquals("AC-7K2QM-4ZD9X", pendientes.data.items.single().codigoSeguimiento)
        assertEquals(2, pendientes.data.restriccionesSinRemapear)
    }

    @Test
    fun detailCarriesTheMergeSuggestion() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"data":{"incidente":${incidente()},"tramosSugeridos":[123450001],"sugerenciaFusion":{"id":"22222222-2222-4222-8222-222222222222",""" +
                    """"codigoSeguimiento":"AC-AAAAA-BBBBB","distanciaM":42.5,"fechaReporte":"2026-12-09T14:00:00+00:00"},"restricciones":[]},"meta":{}}"""
            )
        )

        val detail = (repository.detail("11111111-1111-4111-8111-111111111111") as ApiResult.Ok).data

        assertEquals("/api/incidentes/11111111-1111-4111-8111-111111111111", server.takeRequest().path)
        assertEquals(listOf(123450001L), detail.tramosSugeridos)
        assertEquals("AC-AAAAA-BBBBB", detail.sugerenciaFusion!!.codigoSeguimiento)
        assertEquals(42.5, detail.sugerenciaFusion!!.distanciaM, 0.0)
    }

    @Test
    fun photoIsReadAsBytesAndAMissingPhotoIsExplained() = runTest {
        server.enqueue(MockResponse().setHeader("Content-Type", "image/jpeg").setBody(Buffer().write(byteArrayOf(1, 2, 3))))
        server.enqueue(MockResponse().setResponseCode(404).setBody(problemJson(404, "El incidente no tiene foto.")))

        assertArrayEquals(byteArrayOf(1, 2, 3), (repository.photo("x") as ApiResult.Ok).data)
        assertEquals("/api/incidentes/x/foto", server.takeRequest().path)
        assertEquals(ApiResult.Problem(404, "El incidente no tiene foto."), repository.photo("x"))
    }

    @Test
    fun validateWithoutChangesSendsAnEmptyBodySoTheTypeDefaultApplies() = runTest {
        val (request, error) = buildValidarRequest(1, calleAnegada, hours = 6.0, untilResolved = false)
        assertNull(error)
        server.enqueue(accion("Validado"))

        val result = repository.validate("id-1", request!!)

        val recorded = server.takeRequest()
        assertEquals("/api/incidentes/id-1/validar", recorded.path)
        assertEquals("{}", recorded.body.readUtf8())
        assertEquals("Validado", (result as ApiResult.Ok).data.estado)
    }

    @Test
    fun validateRequestCarriesOnlyWhatTheValidatorChanged() {
        assertEquals(ValidarRequest(vigenciaHoras = 3.0) to null, buildValidarRequest(1, calleAnegada, 3.0, false))
        assertEquals(ValidarRequest() to null, buildValidarRequest(1, calleAnegada, null, false))
        assertEquals(ValidarRequest(idTipo = 5) to null, buildValidarRequest(1, calleBloqueada, 24.0, false))
        assertEquals(ValidarRequest(idTipo = 5, hastaResolver = true) to null, buildValidarRequest(1, calleBloqueada, 24.0, true))
        // "Hasta resolver" solo existe en los tipos que lo admiten.
        assertEquals(ValidarRequest(vigenciaHoras = 12.0) to null, buildValidarRequest(1, calleAnegada, 12.0, true))
        assertEquals(null to ValidadorMessages.HORAS_INVALIDAS, buildValidarRequest(1, calleAnegada, 0.0, false))
        assertEquals(null to ValidadorMessages.HORAS_INVALIDAS, buildValidarRequest(1, calleAnegada, 8761.0, false))
        assertEquals(ValidarRequest(vigenciaHoras = 8760.0) to null, buildValidarRequest(1, calleAnegada, 8760.0, false))
    }

    @Test
    fun adjustedValidationTravelsAsJson() = runTest {
        server.enqueue(accion("Validado"))
        repository.validate("id-1", ValidarRequest(idTipo = 5, hastaResolver = true))
        assertEquals("""{"idTipo":5,"hastaResolver":true}""", server.takeRequest().body.readUtf8())
    }

    @Test
    fun deriveRejectMergeAndResolveHitTheirEndpoints() = runTest {
        repeat(4) { server.enqueue(accion("Derivado")) }

        repository.derive("id-1", 7)
        repository.reject("id-1", "  Duplicado  ")
        repository.merge("id-1", "22222222-2222-4222-8222-222222222222")
        repository.resolve("id-1")

        val derivar = server.takeRequest()
        assertEquals("/api/incidentes/id-1/derivar" to """{"idEntidad":7}""", derivar.path to derivar.body.readUtf8())
        val rechazar = server.takeRequest()
        assertEquals("/api/incidentes/id-1/rechazar" to """{"motivo":"Duplicado"}""", rechazar.path to rechazar.body.readUtf8())
        val fusionar = server.takeRequest()
        assertEquals("/api/incidentes/id-1/fusionar" to """{"idIncidenteDestino":"22222222-2222-4222-8222-222222222222"}""", fusionar.path to fusionar.body.readUtf8())
        val resolver = server.takeRequest()
        assertEquals("POST", resolver.method)
        assertEquals("/api/incidentes/id-1/resolver", resolver.path)
    }

    @Test
    fun rejectWithoutReasonSendsAnEmptyObject() = runTest {
        server.enqueue(accion("Rechazado"))
        repository.reject("id-1", "   ")
        assertEquals("{}", server.takeRequest().body.readUtf8())
    }

    @Test
    fun conflictsKeepTheApiMessage() = runTest {
        val detail = "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar."
        server.enqueue(MockResponse().setResponseCode(409).setBody(problemJson(409, detail)))

        assertEquals(ApiResult.Problem(409, detail), repository.validate("id-1", ValidarRequest()))
    }

    @Test
    fun entitiesComeFromTheTeamEndpointThatValidatorsCanRead() = runTest {
        // GET /api/entidades/activas (T12c, política AlertaValidador): solo activas, sin campos de administración.
        server.enqueue(
            MockResponse().setBody(
                """{"data":{"items":[{"idEntidad":1,"nombre":"Activa","canalOficialUrl":null,"canalOficialTexto":null,"verificado":false}]},"meta":{}}"""
            )
        )
        server.enqueue(MockResponse().setResponseCode(403))

        assertEquals(listOf("Activa"), (repository.entities() as ApiResult.Ok).data.map { it.nombre })
        val request = server.takeRequest()
        assertEquals("GET", request.method)
        assertEquals("/api/entidades/activas", request.path)
        assertEquals(ApiResult.Problem(403, ValidadorMessages.ENTIDADES_SIN_PERMISO), repository.entities())
    }

    @Test
    fun responsesNeverCarryReporterAccountFields() {
        // §14.1: el DTO del equipo no tiene campos de la cuenta que reportó.
        val names = com.visordatossig.alerta.network.IncidenteEquipo.serializer().descriptor.let { d -> (0 until d.elementsCount).map(d::getElementName) }
        names.forEach { assertEquals(it, false, it.contains("cuenta", ignoreCase = true) || it.contains("email", ignoreCase = true)) }
    }
}
