package com.visordatossig.alerta.route

import com.visordatossig.alerta.nav.Direction
import com.visordatossig.alerta.nav.ManeuverSource
import com.visordatossig.alerta.nav.ManeuverType
import com.visordatossig.alerta.nav.NavFixtures
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.TimeUnit

/**
 * S26: la ruta para navegar pide a OSRM `steps=true`. Si la API devuelve otra geometría (desvío por un corte validado),
 * las maniobras salen de OSRM con puntos de paso sobre esa geometría; si eso falla, de los giros de la geometría.
 */
class RouteRepositoryStepsTest {

    private lateinit var maps: MockWebServer
    private lateinit var api: MockWebServer
    private lateinit var repository: RouteRepository

    private val origin = LatLon(-17.7834, -63.1821)
    private val destination = LatLon(-17.832, -63.126)

    @Before
    fun setUp() {
        maps = MockWebServer().apply { start() }
        api = MockWebServer().apply { start() }
        val client = OkHttpClient.Builder().readTimeout(5, TimeUnit.SECONDS).build()
        repository = RouteRepository(
            apiRetrofit(maps.url("/").toString(), client).create(MapServerApi::class.java),
            apiRetrofit(api.url("/").toString(), client).create(IncidentesApi::class.java),
        )
    }

    @After
    fun tearDown() {
        maps.shutdown()
        api.shutdown()
    }

    private fun rutaJson(body: String) = MockResponse().setBody("""{"data":$body,"meta":{}}""")

    private fun grafoJson(points: List<LatLon>) = rutaJson(
        """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
            """"coordinates":[${points.joinToString(",") { "[${it.lon},${it.lat}]" }}]},"distanciaM":3893.1,"duracionS":580.0,"tramos":[]}}"""
    )

    @Test
    fun anOsrmRouteCarriesItsSteps() = runTest {
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null}"""))

        val found = repository.route(origin, destination, steps = true) as RouteOutcome.Found

        assertEquals(
            "/osrm/route/v1/driving/-63.182100,-17.783400;-63.126000,-17.832000?overview=full&geometries=polyline6&steps=true",
            maps.takeRequest(5, TimeUnit.SECONDS)!!.path,
        )
        assertEquals("osrm", found.motor)
        assertEquals(ManeuverSource.Osrm, found.maneuverSource)
        assertEquals(20, found.maneuvers.size)
        assertEquals("Calle Arenales", found.maneuvers[1].street)
        assertEquals(Direction.Right, found.maneuvers[1].direction)
        // La geometría que se verifica con la API es la misma polilínea de OSRM.
        val body = api.takeRequest(5, TimeUnit.SECONDS)!!.body.readUtf8()
        assertTrue(body.contains("\"osrmPrecision\":6"))
        assertEquals(1, maps.requestCount)
    }

    @Test
    fun aDetourOfTheApiGetsItsStepsFromViaPoints() = runTest {
        val via = NavFixtures.osrm("via_waypoints").routes.first()
        val apiGeometry = Polyline.decode(via.geometry!!, 6)
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        api.enqueue(grafoJson(apiGeometry))
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("via_waypoints")))

        val found = repository.route(origin, destination, steps = true) as RouteOutcome.Found

        maps.takeRequest(5, TimeUnit.SECONDS)!!
        val viaRequest = maps.takeRequest(5, TimeUnit.SECONDS)!!.path!!
        val coordinates = viaRequest.substringAfter("/osrm/route/v1/driving/").substringBefore('?').split(';')
        assertTrue(coordinates.size in 3..22)
        assertTrue(viaRequest, viaRequest.endsWith("?overview=full&geometries=polyline6&steps=true&waypoints=0;${coordinates.size - 1}"))
        assertEquals(String.format(java.util.Locale.ROOT, "%.6f,%.6f", apiGeometry.first().lon, apiGeometry.first().lat), coordinates.first())
        assertEquals("grafo", found.motor)
        assertEquals(apiGeometry, found.geometry)
        assertEquals(ManeuverSource.OsrmVia, found.maneuverSource)
        assertEquals(15, found.maneuvers.size)
        assertEquals("Avenida Argomosa", found.maneuvers[2].street)
    }

    @Test
    fun withoutUsableViaStepsTheTurnsComeFromTheGeometry() = runTest {
        val apiGeometry = listOf(NavFixtures.A, NavFixtures.B, NavFixtures.C)
        maps.enqueue(MockResponse().setResponseCode(502))
        api.enqueue(grafoJson(apiGeometry))
        maps.enqueue(MockResponse().setResponseCode(429))

        val found = repository.route(NavFixtures.A, NavFixtures.C, steps = true) as RouteOutcome.Found

        assertEquals(ManeuverSource.Geometry, found.maneuverSource)
        assertEquals(listOf(ManeuverType.Depart, ManeuverType.Turn, ManeuverType.Arrive), found.maneuvers.map { it.type })
        assertTrue(found.osrmUnavailable)
    }

    @Test
    fun viaStepsThatLeaveTheApiGeometryAreNotUsed() = runTest {
        // La API desvía por la L; OSRM responde con otra ruta (la del centro al sur): no coincide, se usan los giros.
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        api.enqueue(grafoJson(listOf(NavFixtures.A, NavFixtures.B, NavFixtures.C)))
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))

        val found = repository.route(NavFixtures.A, NavFixtures.C, steps = true) as RouteOutcome.Found

        assertEquals(ManeuverSource.Geometry, found.maneuverSource)
        assertEquals(Direction.Right, found.maneuvers[1].direction)
    }

    @Test
    fun theRateLimitStatusIsKept() = runTest {
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        api.enqueue(MockResponse().setResponseCode(429).setBody(problemJson(429, "Demasiados pedidos de ruta.")))

        val error = repository.route(origin, destination, steps = true) as RouteOutcome.Error

        assertEquals(429, error.status)
        assertEquals("Demasiados pedidos de ruta.", error.message)
    }

    @Test
    fun withoutStepsTheRequestStaysAsBefore() = runTest {
        maps.enqueue(MockResponse().setBody(NavFixtures.osrmText("centro_a_sur")))
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":null,"ruta":null}"""))

        val found = repository.route(origin, destination) as RouteOutcome.Found

        assertEquals("/osrm/route/v1/driving/-63.182100,-17.783400;-63.126000,-17.832000?overview=full&geometries=polyline6", maps.takeRequest(5, TimeUnit.SECONDS)!!.path)
        assertTrue(found.maneuvers.isEmpty())
        assertEquals(null, found.maneuverSource)
    }
}
