package com.visordatossig.alerta.places

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/** PT-24: lugares guardados por `/api/lugares` (backend/docs/notificaciones.md). */
class PlacesRepositoryTest {

    private lateinit var server: MockWebServer
    private lateinit var repository: PlacesRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        repository = PlacesRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(LugaresApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    private fun lugarJson(id: String = CASA, nombre: String = "Casa", recibir: Boolean = true) =
        """{"id":"$id","nombre":"$nombre","lat":-17.7833,"lon":-63.1821,"recibirAvisos":$recibir,"fechaAlta":"2026-12-09T10:00:00+00:00"}"""

    private fun creado(id: String = CASA, nombre: String = "Casa", recibir: Boolean = true) =
        MockResponse().setResponseCode(201).setBody("""{"data":${lugarJson(id, nombre, recibir)},"meta":{}}""")

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    private val casa = LugarGuardado(CASA, "Casa", -17.7833, -63.1821, true, "2026-12-09T10:00:00+00:00")

    @Test
    fun listReadsTheItemsAndTheServerLimit() = runTest {
        server.enqueue(MockResponse().setBody("""{"data":{"items":[${lugarJson()},${lugarJson(TRABAJO, "Trabajo", false)}],"maximo":10},"meta":{}}"""))

        val list = (repository.list() as ApiResult.Ok).data

        val request = server.takeRequest()
        assertEquals("GET", request.method)
        assertEquals("/api/lugares", request.path)
        assertEquals(listOf(casa, LugarGuardado(TRABAJO, "Trabajo", -17.7833, -63.1821, false, "2026-12-09T10:00:00+00:00")), list.items)
        assertEquals(10, list.maximo)
    }

    @Test
    fun addSendsTheTrimmedNamePointAndNoticeChoice() = runTest {
        server.enqueue(creado(recibir = false))

        val result = repository.add("  Casa  ", LatLon(-17.7833, -63.1821), recibirAvisos = false)

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/lugares", request.path)
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("Casa", body["nombre"]!!.jsonPrimitive.content)
        assertEquals(-17.7833, body["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(-63.1821, body["lon"]!!.jsonPrimitive.double, 0.0)
        assertEquals(false, body["recibirAvisos"]!!.jsonPrimitive.boolean)
        assertEquals(casa.copy(recibirAvisos = false), (result as ApiResult.Ok).data)
    }

    @Test
    fun theServerLimitMessageIsShownAsIs() = runTest {
        server.enqueue(problem(409, "Ya guardaste 10 lugares, el máximo. Borrá uno para guardar otro."))

        assertEquals(
            ApiResult.Problem(409, "Ya guardaste 10 lugares, el máximo. Borrá uno para guardar otro."),
            repository.add("Casa", LatLon(-17.78, -63.18), recibirAvisos = true),
        )
    }

    @Test
    fun aBlankOrTooLongNameNeverReachesTheApi() = runTest {
        assertEquals(ApiResult.Problem(400, PlacesMessages.NOMBRE_INVALIDO), repository.add("   ", LatLon(-17.78, -63.18), true))
        assertEquals(ApiResult.Problem(400, PlacesMessages.NOMBRE_INVALIDO), repository.add("x".repeat(101), LatLon(-17.78, -63.18), true))
        assertEquals(ApiResult.Problem(400, PlacesMessages.SIN_UBICACION), repository.add("Casa", null, true))
        assertEquals(0, server.requestCount)
    }

    @Test
    fun aHundredCharacterNameIsAccepted() = runTest {
        server.enqueue(creado(nombre = "x".repeat(100)))

        assertTrue(repository.add("x".repeat(100), LatLon(-17.78, -63.18), true) is ApiResult.Ok)
        assertEquals(1, server.requestCount)
    }

    @Test
    fun deleteCallsTheApiAndAMissingPlaceShowsItsMessage() = runTest {
        server.enqueue(MockResponse().setResponseCode(204))
        server.enqueue(problem(404, "El lugar no existe."))

        assertEquals(ApiResult.Ok(Unit), repository.delete(CASA))
        assertEquals(ApiResult.Problem(404, "El lugar no existe."), repository.delete(CASA))

        val request = server.takeRequest()
        assertEquals("DELETE", request.method)
        assertEquals("/api/lugares/$CASA", request.path)
    }

    @Test
    fun deleteWithoutNetworkIsANetworkResult() = runTest {
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertTrue(repository.delete(CASA) is ApiResult.Network)
    }

    @Test
    fun changingNoticesSavesTheNewPlaceFirstAndThenDeletesTheOldOne() = runTest {
        server.enqueue(creado(TRABAJO, recibir = false))
        server.enqueue(MockResponse().setResponseCode(204))

        val result = repository.setRecibirAvisos(casa, enabled = false)

        val post = server.takeRequest()
        assertEquals("POST /api/lugares", "${post.method} ${post.path}")
        val body = ApiJson.parseToJsonElement(post.body.readUtf8()).jsonObject
        assertEquals("Casa", body["nombre"]!!.jsonPrimitive.content)
        assertEquals(false, body["recibirAvisos"]!!.jsonPrimitive.boolean)
        assertEquals("DELETE /api/lugares/$CASA", server.takeRequest().let { "${it.method} ${it.path}" })
        assertEquals(TRABAJO, (result as ApiResult.Ok).data.id)
        assertEquals(false, result.data.recibirAvisos)
    }

    @Test
    fun atTheLimitChangingNoticesDeletesFirstAndSavesAgain() = runTest {
        server.enqueue(problem(409, "Ya guardaste 10 lugares, el máximo. Borrá uno para guardar otro."))
        server.enqueue(MockResponse().setResponseCode(204))
        server.enqueue(creado(TRABAJO, recibir = false))

        val result = repository.setRecibirAvisos(casa, enabled = false)

        assertEquals("POST /api/lugares", server.takeRequest().let { "${it.method} ${it.path}" })
        assertEquals("DELETE /api/lugares/$CASA", server.takeRequest().let { "${it.method} ${it.path}" })
        assertEquals("POST /api/lugares", server.takeRequest().let { "${it.method} ${it.path}" })
        assertEquals(false, (result as ApiResult.Ok).data.recibirAvisos)
    }

    @Test
    fun ifTheSecondSaveFailsTheOriginalPlaceIsRestored() = runTest {
        server.enqueue(problem(409, "Ya guardaste 10 lugares, el máximo. Borrá uno para guardar otro."))
        server.enqueue(MockResponse().setResponseCode(204))
        server.enqueue(problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."))
        server.enqueue(creado(TRABAJO, recibir = true))

        val result = repository.setRecibirAvisos(casa, enabled = false)

        repeat(3) { server.takeRequest() }
        val restore = ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
        assertEquals("Casa", restore["nombre"]!!.jsonPrimitive.content)
        assertEquals(true, restore["recibirAvisos"]!!.jsonPrimitive.boolean)
        assertEquals(ApiResult.Problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."), result)
    }

    @Test
    fun ifTheOldPlaceCannotBeDeletedTheNewCopyIsRemoved() = runTest {
        server.enqueue(creado(TRABAJO, recibir = false))
        server.enqueue(problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."))
        server.enqueue(MockResponse().setResponseCode(204))

        val result = repository.setRecibirAvisos(casa, enabled = false)

        server.takeRequest()
        server.takeRequest()
        assertEquals("DELETE /api/lugares/$TRABAJO", server.takeRequest().let { "${it.method} ${it.path}" })
        assertEquals(ApiResult.Problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."), result)
    }

    @Test
    fun sameNoticeValueDoesNotCallTheApi() = runTest {
        assertEquals(ApiResult.Ok(casa), repository.setRecibirAvisos(casa, enabled = true))
        assertEquals(0, server.requestCount)
    }

    private companion object {
        const val CASA = "aaaaaaaa-0000-4000-8000-000000000001"
        const val TRABAJO = "aaaaaaaa-0000-4000-8000-000000000002"
    }
}
