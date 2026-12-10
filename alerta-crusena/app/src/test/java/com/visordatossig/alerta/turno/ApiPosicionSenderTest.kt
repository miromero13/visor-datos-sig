package com.visordatossig.alerta.turno

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.PosicionCuadrillaRequest
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.double
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.TimeUnit

/** C7: `POST /api/cuadrillas/posicion` → 204; 400 coordenadas inválidas, 401 sesión, 403 sin rol Cuadrilla. */
class ApiPosicionSenderTest {

    private lateinit var server: MockWebServer
    private lateinit var sender: ApiPosicionSender

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        val client = OkHttpClient.Builder().readTimeout(2, TimeUnit.SECONDS).build()
        sender = ApiPosicionSender(apiRetrofit(server.url("/").toString(), client).create(CuadrillasApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    private val completo = PosicionCuadrillaRequest(
        lat = -17.7833,
        lon = -63.1821,
        precisionM = 6.0,
        rumboGrados = 180.5,
        velocidadMs = 3.25,
        fechaDispositivo = "2026-12-10T10:30:00-04:00",
        ejecucionesEnCola = 3,
        turno = "activo",
    )

    @Test
    fun postsTheContractBodyAndReads204AsOk() = runTest {
        server.enqueue(MockResponse().setResponseCode(204))

        val result = sender.enviar(completo)

        assertEquals(EnvioPosicion.Ok, result)
        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/cuadrillas/posicion", request.path)
        assertTrue(request.getHeader("Content-Type")!!.startsWith("application/json"))
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals(
            setOf("lat", "lon", "precisionM", "rumboGrados", "velocidadMs", "fechaDispositivo", "ejecucionesEnCola", "turno"),
            body.keys,
        )
        assertEquals(-17.7833, body["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(-63.1821, body["lon"]!!.jsonPrimitive.double, 0.0)
        assertEquals(6.0, body["precisionM"]!!.jsonPrimitive.double, 0.0)
        assertEquals(180.5, body["rumboGrados"]!!.jsonPrimitive.double, 0.0)
        assertEquals(3.25, body["velocidadMs"]!!.jsonPrimitive.double, 0.0)
        assertEquals("2026-12-10T10:30:00-04:00", body["fechaDispositivo"]!!.jsonPrimitive.content)
        assertEquals(3, body["ejecucionesEnCola"]!!.jsonPrimitive.int)
        assertEquals("activo", body["turno"]!!.jsonPrimitive.content)
    }

    @Test
    fun optionalFieldsAreOmittedWhenThePhoneDoesNotReportThem() = runTest {
        server.enqueue(MockResponse().setResponseCode(204))

        sender.enviar(completo.copy(precisionM = null, rumboGrados = null, velocidadMs = null, turno = "fin", ejecucionesEnCola = 0))

        val body = ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
        assertEquals(setOf("lat", "lon", "fechaDispositivo", "ejecucionesEnCola", "turno"), body.keys)
        assertEquals("fin", body["turno"]!!.jsonPrimitive.content)
        assertEquals(0, body["ejecucionesEnCola"]!!.jsonPrimitive.int)
    }

    @Test
    fun mapsTheContractStatuses() = runTest {
        server.enqueue(problem(401, "Sesión vencida"))
        server.enqueue(problem(403, "Sin rol"))
        server.enqueue(problem(400, "Coordenadas inválidas"))
        server.enqueue(problem(503, "No disponible"))
        server.enqueue(problem(429, "Muchos pedidos"))

        assertEquals(EnvioPosicion.SesionVencida, sender.enviar(completo))
        assertEquals(EnvioPosicion.SinRol, sender.enviar(completo))
        assertEquals(EnvioPosicion.Invalido("Coordenadas inválidas"), sender.enviar(completo))
        assertTrue(sender.enviar(completo) is EnvioPosicion.Reintentar)
        assertTrue(sender.enviar(completo) is EnvioPosicion.Reintentar)
        server.shutdown() // sin red
        assertTrue(sender.enviar(completo) is EnvioPosicion.Reintentar)
    }
}
