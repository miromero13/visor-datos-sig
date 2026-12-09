package com.visordatossig.alerta.map

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiRetrofit
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.Locale

/** Incidentes validados en el mapa ciudadano (`GET /api/public/incidentes?bbox=`). */
class PublicIncidentsTest {

    private lateinit var server: MockWebServer
    private lateinit var repository: PublicIncidentsRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        repository = PublicIncidentsRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    @Test
    fun loadsTheFeaturesOfTheVisibleBox() = runTest {
        server.enqueue(
            MockResponse().setBody(
                """{"data":{"type":"FeatureCollection","features":[""" +
                    """{"type":"Feature","id":"i-1","geometry":{"type":"Point","coordinates":[-63.18,-17.78]},"properties":{"idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje","estado":"Validado","fechaValidacion":"2026-12-09T15:00:00+00:00","vigenteHasta":"2026-12-09T21:00:00+00:00","derivadoA":null}},""" +
                    """{"type":"Feature","id":"i-2","geometry":{"type":"Point","coordinates":[-63.17,-17.79]},"properties":{"idTipo":6,"tipo":"Bache","categoria":"TransitoVias","estado":"Derivado","derivadoA":{"nombre":"E","etiqueta":"Derivado a E","verificado":false}}}]},"meta":{}}"""
            )
        )
        val previous = Locale.getDefault()
        Locale.setDefault(Locale.GERMANY)
        val result = try {
            repository.load(BBox(-63.25, -17.85, -63.1, -17.7))
        } finally {
            Locale.setDefault(previous)
        }

        assertEquals("/api/public/incidentes?bbox=-63.250000%2C-17.850000%2C-63.100000%2C-17.700000", server.takeRequest().path)
        val items = (result as ApiResult.Ok).data
        assertEquals(listOf("i-1", "i-2"), items.map { it.id })
        assertEquals(-17.78, items[0].lat, 0.0)
        assertEquals(-63.18, items[0].lon, 0.0)
        assertEquals("Calle anegada", items[0].tipo)
        assertEquals("Derivado a E", items[1].derivadoA)
    }

    @Test
    fun anInvalidBoxIsNotRequested() = runTest {
        val result = repository.load(BBox(-63.1, -17.85, -63.25, -17.7))
        assertTrue((result as ApiResult.Ok).data.isEmpty())
        assertEquals(0, server.requestCount)
    }
}
