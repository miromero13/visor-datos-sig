package com.visordatossig.alerta.report

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.AvisoSeguridad
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.NumeroEmergencia
import com.visordatossig.alerta.network.apiRetrofit
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/** PT-23, V28, P13: catálogo de la API y aviso de seguridad de Riesgo sin números inventados. */
class CatalogTest {

    private lateinit var server: MockWebServer
    private lateinit var catalog: CatalogRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        catalog = CatalogRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    /** Forma real de `GET /api/public/tipos-incidente` (IncidenteEndpoints), recortada a dos categorías. */
    private val catalogJson =
        """{"data":{"categorias":[""" +
            """{"categoria":"AguaDrenaje","nombre":"Agua y drenaje","tipos":[{"idTipo":1,"codigo":"CalleAnegada","nombre":"Calle anegada","restriccionRuteo":"Bloqueo","vigenciaPorDefectoHoras":6,"vigenciaHastaResolver":false,"muestraAvisoSeguridad":false}]},""" +
            """{"categoria":"Riesgo","nombre":"Riesgo","tipos":[{"idTipo":13,"codigo":"CableCaido","nombre":"Cable caído","restriccionRuteo":"Bloqueo","vigenciaPorDefectoHoras":24,"vigenciaHastaResolver":true,"muestraAvisoSeguridad":true}]}],""" +
            """"avisoSeguridad":{"texto":"Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá.","numerosEmergencia":[],"numerosVerificados":false}},"meta":{}}"""

    @Test
    fun catalogComesFromThePublicEndpointAndIsCached() = runTest {
        server.enqueue(MockResponse().setBody(catalogJson))

        val first = catalog.load() as ApiResult.Ok
        val second = catalog.load() as ApiResult.Ok

        assertEquals(1, server.requestCount)
        assertEquals("/api/public/tipos-incidente", server.takeRequest().path)
        assertEquals(listOf("Agua y drenaje", "Riesgo"), first.data.categorias.map { it.nombre })
        val cable = first.data.categorias[1].tipos.single()
        assertEquals(13, cable.idTipo)
        assertEquals(24, cable.vigenciaPorDefectoHoras)
        assertTrue(cable.vigenciaHastaResolver)
        assertEquals(first, second)
    }

    @Test
    fun aFailedLoadIsNotCached() = runTest {
        server.enqueue(MockResponse().setResponseCode(503))
        server.enqueue(MockResponse().setBody(catalogJson))

        assertTrue(catalog.load() is ApiResult.Problem)
        assertTrue(catalog.load() is ApiResult.Ok)
        assertEquals(2, server.requestCount)
    }

    @Test
    fun riesgoShowsTheNoticeWithoutNumbersWhileTheyAreUnverified() = runTest {
        server.enqueue(MockResponse().setBody(catalogJson))
        val data = (catalog.load() as ApiResult.Ok).data
        val riesgo = data.categorias.first { it.categoria == "Riesgo" }

        val notice = safetyNoticeFor(riesgo, riesgo.tipos.single(), data.avisoSeguridad)!!

        assertEquals("Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá.", notice.text)
        assertTrue(notice.numbers.isEmpty())
        assertTrue(notice.numbersPending)
        assertNull(safetyNoticeFor(data.categorias.first(), data.categorias.first().tipos.single(), data.avisoSeguridad))
    }

    @Test
    fun numbersAreShownOnlyWhenTheApiMarksThemVerified() {
        val riesgo = com.visordatossig.alerta.network.CategoriaIncidente("Riesgo", "Riesgo")
        val numbers = listOf(NumeroEmergencia("Bomberos", "000"), NumeroEmergencia("Sin número", " "))

        val unverified = safetyNoticeFor(riesgo, null, AvisoSeguridad("Texto", numbers, numerosVerificados = false))!!
        val verified = safetyNoticeFor(riesgo, null, AvisoSeguridad("Texto", numbers, numerosVerificados = true))!!

        assertTrue(unverified.numbers.isEmpty())
        assertTrue(unverified.numbersPending)
        assertEquals(listOf(NumeroEmergencia("Bomberos", "000")), verified.numbers)
        assertEquals(false, verified.numbersPending)
    }

    @Test
    fun noticeFallsBackToThePlanCopyWhenTheApiSendsNoText() {
        val riesgo = com.visordatossig.alerta.network.CategoriaIncidente("Riesgo", "Riesgo")
        assertEquals(SafetyMessages.DEFAULT_TEXT, safetyNoticeFor(riesgo, null, null)!!.text)
    }

    @Test
    fun everyIncidentStateHasCitizenCopy() {
        val states = listOf("Pendiente", "Validado", "Derivado", "Resuelto", "Expirado", "Rechazado", "Fusionado")
        states.forEach { assertTrue(it, estadoCiudadano(it).detalle.isNotBlank()) }
        assertEquals("Derivado", estadoCiudadano("Derivado", null).titulo)
    }
}
