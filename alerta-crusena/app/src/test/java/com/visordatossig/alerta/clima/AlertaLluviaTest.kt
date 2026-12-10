package com.visordatossig.alerta.clima

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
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

/**
 * Aviso de lluvia del radar (S22): sale solo de `GET /api/public/clima/alerta` (AlertaDtos.Publica). Sin barras por
 * hora: la API no tiene esa serie. Los valores de estas pruebas son de prueba, con la forma real de la respuesta.
 */
class AlertaLluviaTest {

    private lateinit var server: MockWebServer
    private lateinit var clima: ClimaRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        clima = ClimaRepository(apiRetrofit(server.url("/").toString(), OkHttpClient()).create(IncidentesApi::class.java))
    }

    @After
    fun tearDown() = server.shutdown()

    @Test
    fun theAlertIsReadFromThePublicEndpointWithItsRecordedShape() = runTest {
        server.enqueue(MockResponse().setBody(activaJson))

        val alerta = (clima.alerta() as ApiResult.Ok).data

        assertEquals("/api/public/clima/alerta", server.takeRequest().path)
        assertEquals("Naranja", alerta.nivel)
        assertTrue(alerta.alertaActiva)
        assertEquals("Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).", alerta.mensaje)
        assertEquals(12.4, alerta.lluviaObservadaMm!!, 0.0)
        assertEquals(31.0, alerta.precipitacionMm!!, 0.0)
        assertEquals(9.5, alerta.precipitacionMaxHorariaMm!!, 0.0)
        assertEquals(25.0, alerta.umbralMm!!, 0.0)
        assertEquals("Open-Meteo", alerta.fuente)
        assertEquals("2026-12-09T15:00:00+00:00", alerta.fechaPronostico)
    }

    @Test
    fun theNoDataShapeParsesWithNullFigures() = runTest {
        server.enqueue(MockResponse().setBody(sinDatosJson))

        val alerta = (clima.alerta() as ApiResult.Ok).data

        assertEquals("SinDatos", alerta.nivel)
        assertNull(alerta.lluviaObservadaMm)
        assertNull(alerta.precipitacionMm)
        assertNull(alerta.fechaPronostico)
        assertTrue(alerta.desactualizado)
    }

    @Test
    fun anActiveAlertBecomesTheBannerWithTheFiguresExactlyAsReturned() = runTest {
        server.enqueue(MockResponse().setBody(activaJson))
        val banner = rainBanner((clima.alerta() as ApiResult.Ok).data)!!

        assertEquals("Naranja", banner.nivel)
        assertEquals("Alerta naranja", banner.titulo)
        assertEquals("Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).", banner.mensaje)
        assertEquals("Lluvia observada: 12,4 mm · Pronóstico: 31 mm (máx. 9,5 mm por hora)", banner.lluvia)
        assertEquals("Umbral: 25 mm · fuente: Registro de anegamientos 2025", banner.umbral)
        assertEquals("Fuente: Open-Meteo · pronóstico del 09/12/2026 11:00 (hora de Santa Cruz)", banner.fuente)
        assertEquals(false, banner.desactualizado)
        assertEquals(ATRIBUCION, banner.atribucion)
    }

    @Test
    fun noBannerWithoutAnActiveAlert() {
        val base = AlertaLluviaPublica(nivel = "Amarilla", alertaActiva = true, mensaje = "m")
        assertTrue(rainBanner(base) != null)
        assertNull(rainBanner(base.copy(alertaActiva = false)))
        assertNull(rainBanner(base.copy(nivel = "Normal")))
        assertNull(rainBanner(base.copy(nivel = "SinUmbralCalibrado", alertaActiva = false)))
        assertNull(rainBanner(base.copy(nivel = "SinDatos", alertaActiva = false)))
        assertEquals("Alerta roja", rainBanner(base.copy(nivel = "Roja"))!!.titulo)
    }

    @Test
    fun onlyTheFiguresTheApiGaveAreShown() {
        val base = AlertaLluviaPublica(nivel = "Roja", alertaActiva = true, mensaje = "m")
        val banner = rainBanner(base)!!
        assertNull(banner.lluvia)
        assertNull(banner.umbral)
        assertEquals("Fuente: Open-Meteo", banner.fuente)
        assertEquals("Pronóstico: 1.234,5 mm", rainBanner(base.copy(precipitacionMm = 1234.5))!!.lluvia)
        assertEquals("Lluvia observada: 0 mm", rainBanner(base.copy(lluviaObservadaMm = 0.0))!!.lluvia)
        assertEquals("Umbral: 20 mm", rainBanner(base.copy(umbralMm = 20.0))!!.umbral)
        assertEquals(true, rainBanner(base.copy(desactualizado = true))!!.desactualizado)
    }

    private companion object {
        const val ATRIBUCION =
            "Datos meteorológicos de Open-Meteo (CC BY 4.0); condiciones de uso para servicio público pendientes de confirmación (P9)."

        /** Forma de AlertaDtos.Publica con una alerta vigente (valores de prueba). */
        val activaJson =
            """{"data":{"idAlerta":7,"nivel":"Naranja","alertaActiva":true,"aplicaA":"AguaDrenaje",""" +
                """"mensaje":"Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).","lluviaObservadaMm":12.4,""" +
                """"precipitacionMm":31.0,"precipitacionMaxHorariaMm":9.5,"umbralMm":25.0,"fuenteUmbral":"Registro de anegamientos 2025",""" +
                """"fuente":"Open-Meteo","fechaPronostico":"2026-12-09T15:00:00+00:00","vigenteDesde":"2026-12-09T15:00:00+00:00",""" +
                """"vigenteHasta":"2026-12-09T21:00:00+00:00","desactualizado":false,"atribucion":"$ATRIBUCION"},"meta":{}}"""

        /** Forma de AlertaDtos.Publica sin ninguna lectura todavía. */
        val sinDatosJson =
            """{"data":{"nivel":"SinDatos","alertaActiva":false,"aplicaA":"AguaDrenaje",""" +
                """"mensaje":"Todavía no hay lecturas de precipitación disponibles.","lluviaObservadaMm":null,"precipitacionMm":null,""" +
                """"precipitacionMaxHorariaMm":null,"umbralMm":null,"fuenteUmbral":null,"fuente":"Open-Meteo","fechaPronostico":null,""" +
                """"vigenteDesde":null,"vigenteHasta":null,"desactualizado":true,"atribucion":"$ATRIBUCION"},"meta":{}}"""
    }
}
