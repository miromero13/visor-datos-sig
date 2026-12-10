package com.visordatossig.alerta.route

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.double
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.TimeUnit

/** PT-24, plan §5.2: Photon y OSRM desde el teléfono, verificación con `POST /api/rutas` y respaldo solo con la API. */
class RouteRepositoryTest {

    private lateinit var maps: MockWebServer
    private lateinit var api: MockWebServer
    private lateinit var repository: RouteRepository

    private val origin = LatLon(-17.7834, -63.1821)
    private val destination = LatLon(-17.832, -63.126)
    private val osrmPoints = listOf(origin, LatLon(-17.79, -63.17), destination)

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

    private fun osrmOk(geometry: String = encode(osrmPoints)) =
        MockResponse().setBody("""{"code":"Ok","routes":[{"geometry":${kotlinx.serialization.json.JsonPrimitive(geometry)},"distance":9860.2,"duration":855.1}],"waypoints":[]}""")

    private fun rutaJson(body: String) = MockResponse().setBody("""{"data":$body,"meta":{}}""")

    private fun sentBody(): JsonObject = ApiJson.parseToJsonElement(api.takeRequest().body.readUtf8()).jsonObject

    @Test
    fun osrmRouteIsVerifiedByTheApiAndKeptWhenNoRestrictionIsCrossed() = runTest {
        maps.enqueue(osrmOk())
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null}"""))

        val outcome = repository.route(origin, destination)

        val osrmRequest = maps.takeRequest()
        assertEquals("/osrm/route/v1/driving/-63.182100,-17.783400;-63.126000,-17.832000?overview=full&geometries=polyline6", osrmRequest.path)
        assertNull("la sesión nunca va al servidor de mapas", osrmRequest.getHeader("Authorization"))
        val request = api.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/rutas", request.path)
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("App", body["canal"]!!.jsonPrimitive.content)
        assertEquals(encode(osrmPoints), body["osrm"]!!.jsonPrimitive.content)
        assertEquals(6, body["osrmPrecision"]!!.jsonPrimitive.int)
        assertEquals(-17.7834, body["origen"]!!.jsonObject["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(-63.126, body["destino"]!!.jsonObject["lon"]!!.jsonPrimitive.double, 0.0)

        outcome as RouteOutcome.Found
        assertEquals("osrm", outcome.motor)
        assertEquals(osrmPoints.size, outcome.geometry.size)
        osrmPoints.zip(outcome.geometry).forEach { (a, b) ->
            assertEquals(a.lat, b.lat, 1e-6)
            assertEquals(a.lon, b.lon, 1e-6)
        }
        assertEquals(9860.2, outcome.distanceM!!, 0.0)
        assertEquals("2026-12-07T21:21:35+00:00", outcome.osmSnapshot)
        assertFalse(outcome.osrmUnavailable)
    }

    @Test
    fun whenTheApiReroutesTheGraphGeometryIsDrawn() = runTest {
        maps.enqueue(osrmOk())
        api.enqueue(
            rutaJson(
                """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
                    """"coordinates":[[-63.1821,-17.7834],[-63.15,-17.8],[-63.126,-17.832]]},"distanciaM":10500.5,"duracionS":930.0,"tramos":[]}}"""
            )
        )

        val outcome = repository.route(origin, destination) as RouteOutcome.Found

        assertEquals("grafo", outcome.motor)
        assertEquals(listOf(LatLon(-17.7834, -63.1821), LatLon(-17.8, -63.15), LatLon(-17.832, -63.126)), outcome.geometry)
        assertEquals(930.0, outcome.durationS!!, 0.0)
        assertFalse(outcome.osrmUnavailable)
    }

    @Test
    fun sinRutaIsReportedWithoutAnyLine() = runTest {
        maps.enqueue(osrmOk())
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"SinRuta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null}"""))

        assertEquals(RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", false), repository.route(origin, destination))
        assertEquals("No hay ruta segura ahora. Probá más tarde.", RouteMessages.NO_ROUTE)
    }

    @Test
    fun fueraDeRedWithoutOsrmNamesThePoint() = runTest {
        maps.enqueue(MockResponse().setResponseCode(502))
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))

        val outcome = repository.route(origin, destination)

        assertEquals(RouteOutcome.OutsideNetwork("destino", 41000, "2026-12-07T21:21:35+00:00", true), outcome)
        assertTrue(RouteMessages.outsideNetwork("destino").startsWith("El destino"))
    }

    @Test
    fun fueraDeRedOrSinCoberturaWithOsrmKeepsTripRouteWithCoverageNotice() = runTest {
        // Backend nuevo: motor=osrm, resultado=Ruta, sinCoberturaIncidentes=true
        maps.enqueue(osrmOk())
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"sinCoberturaIncidentes":true,"punto":"origen","nearest_cm":41000}"""))

        val withFlag = repository.route(origin, destination) as RouteOutcome.Found
        assertEquals("osrm", withFlag.motor)
        assertTrue(withFlag.withoutIncidentCoverage)
        assertEquals(RouteMessages.outsideCoverage("origen"), withFlag.coverageWarning)

        // Respaldo defensivo: backend anterior devuelve FueraDeRed aunque OSRM sí respondió
        maps.enqueue(osrmOk())
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))

        val fallback = repository.route(origin, destination) as RouteOutcome.Found
        assertEquals("osrm", fallback.motor)
        assertTrue(fallback.withoutIncidentCoverage)
        assertEquals(RouteMessages.outsideCoverage("destino"), fallback.coverageWarning)
    }

    @Test
    fun preferGraphSendsPreferirGrafoFlag() = runTest {
        maps.enqueue(osrmOk())
        api.enqueue(
            rutaJson(
                """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
                    """"coordinates":[[-63.1821,-17.7834],[-63.126,-17.832]]},"distanciaM":9000.0,"duracionS":800.0,"tramos":[]}}"""
            )
        )

        val outcome = repository.route(origin, destination, preferGraph = true) as RouteOutcome.Found
        val body = sentBody()
        assertEquals("true", body["preferirGrafo"]!!.jsonPrimitive.content)
        assertEquals("grafo", outcome.motor)
    }

    @Test
    fun unreachableApiPrefersLocalOfflineGraphThenFallsBackToOsrmWithoutCoverage() = runTest {
        maps.enqueue(osrmOk())
        api.enqueue(MockResponse().setResponseCode(503).setBody(problemJson(503, "sin grafo")))
        val offlineRoute = RouteOutcome.Found(listOf(origin, destination), "grafo", 9100.0, 810.0, null, false)

        val online = repository.route(origin, destination)
        assertTrue(online is RouteOutcome.Error && online.unreachable && online.osrmFallback != null)

        // Si el motor local (Rust) encontró ruta, se usa esa (tiene restricciones).
        val viaLocal = online.withOfflineOrOsrmFallback(origin, destination) { _, _ -> offlineRoute }
        assertEquals(offlineRoute, viaLocal)

        // Si no hay copia (ciudadano) o el grafo local dice FueraDeRed, cae a OSRM sin cobertura de incidentes.
        val viaCitizenOsrm = online.withOfflineOrOsrmFallback(origin, destination) { _, _ -> null } as RouteOutcome.Found
        assertEquals("osrm", viaCitizenOsrm.motor)
        assertTrue(viaCitizenOsrm.withoutIncidentCoverage)
        assertEquals(RouteMessages.NO_COVERAGE_API, viaCitizenOsrm.coverageWarning)

        val viaOutOfCoverageOsrm = online.withOfflineOrOsrmFallback(origin, destination) { _, _ ->
            RouteOutcome.OutsideNetwork("origen", 50_000, null, false)
        } as RouteOutcome.Found
        assertEquals("osrm", viaOutOfCoverageOsrm.motor)
        assertTrue(viaOutOfCoverageOsrm.withoutIncidentCoverage)
    }

    @Test
    fun osrmFailuresFallBackToTheApiWithoutGeometry() = runTest {
        val failures = listOf(
            MockResponse().setResponseCode(502),
            MockResponse().setResponseCode(429),
            MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START),
            MockResponse().setBody("""{"code":"NoRoute","routes":[]}"""),
        )
        for (failure in failures) {
            maps.enqueue(failure)
            api.enqueue(
                rutaJson(
                    """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
                        """"coordinates":[[-63.1821,-17.7834],[-63.126,-17.832]]},"distanciaM":9000.0,"duracionS":800.0,"tramos":[]}}"""
                )
            )

            val outcome = repository.route(origin, destination) as RouteOutcome.Found

            val body = sentBody()
            assertFalse("sin osrm la API calcula con el grafo", body.containsKey("osrm"))
            assertFalse(body.containsKey("osrmPrecision"))
            assertEquals("App", body["canal"]!!.jsonPrimitive.content)
            assertEquals("grafo", outcome.motor)
            assertTrue(outcome.osrmUnavailable)
        }
    }

    @Test
    fun apiErrorsKeepTheirDetail() = runTest {
        maps.enqueue(osrmOk())
        val detail = "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos."
        api.enqueue(MockResponse().setResponseCode(503).setBody(problemJson(503, detail)))

        // 503: la API no puede rutear ahora; el equipo calcula en el teléfono con la copia sin conexión (D43).
        assertEquals(RouteOutcome.Error(detail, osrmUnavailable = false, unreachable = true), repository.route(origin, destination))
    }

    @Test
    fun withoutConnectionToTheApiTheErrorIsMarkedUnreachable() = runTest {
        maps.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        api.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        assertEquals(
            RouteOutcome.Error(com.visordatossig.alerta.network.ApiMessages.NETWORK, osrmUnavailable = true, unreachable = true),
            repository.route(origin, destination),
        )

        for (code in listOf(502, 504)) {
            maps.enqueue(osrmOk())
            api.enqueue(MockResponse().setResponseCode(code))
            assertTrue("$code", (repository.route(origin, destination) as RouteOutcome.Error).unreachable)
        }
    }

    @Test
    fun answersOfTheApiAreNotUnreachable() = runTest {
        for (code in listOf(400, 401, 403, 429, 500)) {
            maps.enqueue(osrmOk())
            api.enqueue(MockResponse().setResponseCode(code).setBody(problemJson(code, "detalle $code")))
            assertEquals(RouteOutcome.Error("detalle $code", osrmUnavailable = false), repository.route(origin, destination))
        }
    }

    @Test
    fun photonSearchIsBiasedToSantaCruzAndBuildsLabels() = runTest {
        maps.enqueue(
            MockResponse().setBody(
                """{"type":"FeatureCollection","features":[""" +
                    """{"type":"Feature","geometry":{"type":"Point","coordinates":[-63.1812,-17.7838]},"properties":{"osm_type":"N","osm_id":123,"name":"Plaza 24 de Septiembre","city":"Santa Cruz de la Sierra"}},""" +
                    """{"type":"Feature","geometry":{"type":"Point","coordinates":[-63.17,-17.79]},"properties":{"street":"Calle Libertad","housenumber":"10","district":"Centro","city":"Santa Cruz de la Sierra"}},""" +
                    """{"type":"Feature","geometry":{"type":"Point","coordinates":[-63.17]},"properties":{"name":"Sin coordenadas"}}]}"""
            )
        )

        val result = repository.search(" plaza ") as SearchResult.Ok

        val request = maps.takeRequest()
        assertEquals("/photon/api?q=plaza&lat=-17.7834&lon=-63.1821&limit=6", request.path)
        assertEquals(
            listOf(
                Place("N123", "Plaza 24 de Septiembre, Santa Cruz de la Sierra", -17.7838, -63.1812),
                Place("1--17.79,-63.17", "Calle Libertad 10, Centro, Santa Cruz de la Sierra", -17.79, -63.17),
            ),
            result.places,
        )
    }

    /** Respuesta real de maps.devhooh.com para `manz` (guardada en src/test/resources/photon/manz.json). */
    @Test
    fun theRealPhotonResponseForManzBecomesSixPlaces() = runTest {
        maps.enqueue(MockResponse().setHeader("Content-Type", "application/json").setBody(photonFixture("manz")))

        val result = repository.search("manz")

        assertEquals("/photon/api?q=manz&lat=-17.7834&lon=-63.1821&limit=6", maps.takeRequest().path)
        result as SearchResult.Ok
        assertEquals(
            listOf(
                "Manzana Uno, Centro, Santa Cruz de la Sierra",
                "Manzana Uno, Centro, Santa Cruz de la Sierra",
                "Manzanani, Ayopaya",
                "Manzanal, Municipio Cotagaita",
                "Manzano 4, Chimoré",
            ),
            result.places.take(5).map { it.label },
        )
        assertEquals(6, result.places.size)
        assertEquals(6, result.places.map { it.id }.toSet().size)
        assertEquals(Place("W165847217", "Manzana Uno, Centro, Santa Cruz de la Sierra", -17.7843246, -63.1823053), result.places.first())
    }

    @Test
    fun photonRateLimitAndEmptyQuery() = runTest {
        assertEquals(SearchResult.Ok(emptyList()), repository.search("  "))
        assertEquals(0, maps.requestCount)
        maps.enqueue(MockResponse().setResponseCode(429))
        assertEquals(SearchResult.Error(RouteMessages.SEARCH_TOO_MANY), repository.search("plaza"))
        maps.enqueue(MockResponse().setResponseCode(502))
        assertEquals(SearchResult.Error(RouteMessages.SEARCH_FAILED), repository.search("plaza"))
    }

    companion object {
        /** Respuesta real de Photon guardada como recurso de prueba. */
        fun photonFixture(name: String): String =
            requireNotNull(RouteRepositoryTest::class.java.getResource("/photon/$name.json")) { "falta photon/$name.json" }.readText()

        /** Codificador de referencia (solo pruebas) para armar respuestas de OSRM con `polyline6`. */
        fun encode(points: List<LatLon>, factor: Double = 1e6): String {
            val out = StringBuilder()
            var lastLat = 0L
            var lastLon = 0L
            fun put(v: Long) {
                var value = if (v < 0) (v shl 1).inv() else v shl 1
                while (value >= 0x20) {
                    out.append(((0x20 or (value and 0x1f).toInt()) + 63).toChar())
                    value = value shr 5
                }
                out.append((value.toInt() + 63).toChar())
            }
            for (p in points) {
                val lat = Math.round(p.lat * factor)
                val lon = Math.round(p.lon * factor)
                put(lat - lastLat)
                put(lon - lastLon)
                lastLat = lat
                lastLon = lon
            }
            return out.toString()
        }
    }
}
