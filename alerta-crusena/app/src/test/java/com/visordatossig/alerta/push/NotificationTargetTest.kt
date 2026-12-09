package com.visordatossig.alerta.push

import com.visordatossig.alerta.map.IncidentLocator
import com.visordatossig.alerta.map.LocateResult
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.ui.shell.mode
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Tocar un aviso abre el incidente en la app (datos del mensaje: `tipo` e `idIncidente`, sin coordenadas). */
class NotificationTargetTest {

    @Test
    fun parsesBothMessageTypes() {
        assertEquals(NotificationTarget.IncidenteCerca(ID), NotificationTarget.from("IncidenteCerca", ID))
        assertEquals(NotificationTarget.ReportePendiente(ID), NotificationTarget.from("ReportePendiente", ID))
    }

    @Test
    fun aReportStateChangeOpensTheReporterOwnReportsInCitizenMode() {
        // backend/docs/notificaciones.md: tipo = CambioEstadoReporte, idIncidente y estado (T29).
        val target = NotificationTarget.from("CambioEstadoReporte", ID)

        assertEquals(NotificationTarget.CambioEstadoReporte(ID), target)
        assertEquals(Mode.Ciudadano, target!!.mode())
        assertNull(NotificationTarget.from("CambioEstadoReporte", "no-es-un-id"))
        assertNull(NotificationTarget.from("CambioEstadoReporte", null))
    }

    @Test
    fun theExistingTypesKeepTheirModes() {
        assertEquals(Mode.Ciudadano, NotificationTarget.IncidenteCerca(ID).mode())
        assertEquals(Mode.Validador, NotificationTarget.ReportePendiente(ID).mode())
    }

    @Test
    fun ignoresUnknownTypesAndInvalidIds() {
        assertNull(NotificationTarget.from("Otro", ID))
        assertNull(NotificationTarget.from(null, ID))
        assertNull(NotificationTarget.from("IncidenteCerca", null))
        assertNull(NotificationTarget.from("IncidenteCerca", "no-es-un-id"))
        assertNull(NotificationTarget.from("IncidenteCerca", "../api/admin"))
    }

    @Test
    fun theRouterHandsTheTargetOnceToItsConsumer() {
        val router = NotificationRouter()
        val target = NotificationTarget.ReportePendiente(ID)

        router.open(target)
        router.consume(NotificationTarget.IncidenteCerca(ID))
        assertEquals(target, router.target.value)

        router.consume(target)
        assertNull(router.target.value)
    }

    @Test
    fun theIncidentIsSearchedAroundEachSavedPlaceUntilFound() = runTest {
        val server = MockWebServer().apply { start() }
        try {
            val base = server.url("/").toString()
            val locator = IncidentLocator(
                PlacesRepository(apiRetrofit(base, OkHttpClient()).create(LugaresApi::class.java)),
                PublicIncidentsRepository(apiRetrofit(base, OkHttpClient()).create(IncidentesApi::class.java)),
            )
            server.enqueue(
                MockResponse().setBody(
                    """{"data":{"items":[""" +
                        """{"id":"p1","nombre":"Sin avisos","lat":-17.70,"lon":-63.10,"recibirAvisos":false},""" +
                        """{"id":"p2","nombre":"Casa","lat":-17.78,"lon":-63.18,"recibirAvisos":true},""" +
                        """{"id":"p3","nombre":"Trabajo","lat":-17.80,"lon":-63.20,"recibirAvisos":true}],"maximo":10},"meta":{}}"""
                )
            )
            server.enqueue(MockResponse().setBody("""{"data":{"type":"FeatureCollection","features":[]},"meta":{}}"""))
            server.enqueue(
                MockResponse().setBody(
                    """{"data":{"type":"FeatureCollection","features":[{"type":"Feature","id":"$ID","geometry":{"type":"Point","coordinates":[-63.201,-17.801]},""" +
                        """"properties":{"idTipo":1,"tipo":"Calle anegada","categoria":"AguaDrenaje","estado":"Validado","vigenteHasta":null,"derivadoA":null}}]},"meta":{}}"""
                )
            )

            val result = locator.locate(ID) as LocateResult.Found

            assertEquals("/api/lugares", server.takeRequest().path)
            assertEquals("/api/public/incidentes?bbox=-63.200000%2C-17.800000%2C-63.160000%2C-17.760000", server.takeRequest().path)
            assertEquals("/api/public/incidentes?bbox=-63.220000%2C-17.820000%2C-63.180000%2C-17.780000", server.takeRequest().path)
            assertEquals(ID, result.incident.id)
            assertEquals(-17.801, result.incident.lat, 0.0)
            assertEquals(3, server.requestCount)
        } finally {
            server.shutdown()
        }
    }

    @Test
    fun anIncidentThatIsNoLongerPublicIsExplained() = runTest {
        val server = MockWebServer().apply { start() }
        try {
            val base = server.url("/").toString()
            val locator = IncidentLocator(
                PlacesRepository(apiRetrofit(base, OkHttpClient()).create(LugaresApi::class.java)),
                PublicIncidentsRepository(apiRetrofit(base, OkHttpClient()).create(IncidentesApi::class.java)),
            )
            server.enqueue(MockResponse().setBody("""{"data":{"items":[{"id":"p2","nombre":"Casa","lat":-17.78,"lon":-63.18,"recibirAvisos":true}],"maximo":10},"meta":{}}"""))
            server.enqueue(MockResponse().setBody("""{"data":{"type":"FeatureCollection","features":[]},"meta":{}}"""))

            assertEquals(LocateResult.NotFound(IncidentLocator.NOT_FOUND), locator.locate(ID))
        } finally {
            server.shutdown()
        }
    }

    private companion object {
        const val ID = "11111111-1111-4111-8111-111111111111"
    }
}
