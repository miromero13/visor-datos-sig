package com.visordatossig.alerta.route

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.offline.BlockCrossing
import com.visordatossig.alerta.offline.LocalNetwork
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.offline.OfflineStitch
import com.visordatossig.alerta.testing.S32Case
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

    /** Copia sin conexión de prueba: [local] para `route`, [stitched] para `stitch`; null = sin copia. */
    private class Fallback(private val local: RouteOutcome?, private val stitched: RouteOutcome? = null) : OfflineRouteFallback {
        var routes = 0
        val stitchedWith = mutableListOf<RouteOutcome.Found>()
        override suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome? { routes++; return local }
        override suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): RouteOutcome? { stitchedWith += osrm; return stitched }
    }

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
    fun insideCoverageRoutesDirectlyThroughTheApiGraphWithoutCallingOsrmFirst() = runTest {
        api.enqueue(
            rutaJson(
                """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":{"geometria":{"type":"LineString",""" +
                    """"coordinates":[[-63.1821,-17.7834],[-63.15,-17.8],[-63.126,-17.832]]},"distanciaM":10500.5,"duracionS":930.0,"tramos":[]}}"""
            )
        )

        val outcome = repository.route(origin, destination) as RouteOutcome.Found

        assertEquals(0, maps.requestCount)
        val request = api.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/rutas", request.path)
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("App", body["canal"]!!.jsonPrimitive.content)
        assertFalse("sin osrm la API calcula siempre con el grafo Rust", body.containsKey("osrm"))
        assertFalse(body.containsKey("osrmPrecision"))
        assertEquals(-17.7834, body["origen"]!!.jsonObject["lat"]!!.jsonPrimitive.double, 0.0)
        assertEquals(-63.126, body["destino"]!!.jsonObject["lon"]!!.jsonPrimitive.double, 0.0)

        assertEquals("grafo", outcome.motor)
        assertEquals(listOf(LatLon(-17.7834, -63.1821), LatLon(-17.8, -63.15), LatLon(-17.832, -63.126)), outcome.geometry)
        assertEquals(930.0, outcome.durationS!!, 0.0)
        assertEquals("2026-12-07T21:21:35+00:00", outcome.osmSnapshot)
        assertFalse(outcome.osrmUnavailable)
        assertFalse(outcome.withoutIncidentCoverage)
    }

    @Test
    fun sinRutaIsReportedWithoutAnyLineAndNeverFallsBackToOsrm() = runTest {
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"SinRuta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null}"""))

        assertEquals(RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", false), repository.route(origin, destination))
        assertEquals(0, maps.requestCount)
        assertEquals("No hay ruta segura ahora. Probá más tarde.", RouteMessages.NO_ROUTE)
    }

    @Test
    fun fueraDeRedWithoutOsrmNamesThePoint() = runTest {
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))
        maps.enqueue(MockResponse().setResponseCode(502))

        val outcome = repository.route(origin, destination)

        assertEquals(RouteOutcome.OutsideNetwork("destino", 41000, "2026-12-07T21:21:35+00:00", true), outcome)
        assertTrue(RouteMessages.outsideNetwork("destino").startsWith("El destino"))
    }

    @Test
    fun fueraDeRedSendsOsrmBackToApiForAStitchedDetourAndNeverShowsAnUncheckedOsrmLine() = runTest {
        // Caso 1 (S32): la API contesta motor=osrm sin geometría propia (OSRM sin revisar): no se muestra esa línea; queda
        // solo como candidata para revisarla en el teléfono con la copia.
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))
        maps.enqueue(osrmOk())
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"sinCoberturaIncidentes":true,"coberturaParcial":false,"punto":"destino","nearest_cm":41000}"""))

        val unchecked = repository.route(origin, destination)
        val osrmRequest = maps.takeRequest()
        assertEquals("/osrm/route/v1/driving/-63.182100,-17.783400;-63.126000,-17.832000?overview=full&geometries=polyline6", osrmRequest.path)
        assertNull("la sesión nunca va al servidor de mapas", osrmRequest.getHeader("Authorization"))
        api.takeRequest() // 1er POST sin osrm
        val secondBody = sentBody() // 2do POST con osrm + preferirGrafo
        assertEquals("true", secondBody["preferirGrafo"]!!.jsonPrimitive.content)
        assertTrue(secondBody.containsKey("osrm"))
        assertTrue(unchecked.toString(), unchecked is RouteOutcome.Error && unchecked.noSafeRoute)
        unchecked as RouteOutcome.Error
        assertEquals(RouteMessages.NO_SAFE_ROUTE, unchecked.message)
        assertEquals(osrmPoints, unchecked.uncheckedOsrm!!.geometry)
        assertFalse(unchecked.uncheckedOsrm!!.verified)
        // Sin copia en el teléfono: ninguna ruta, con el mensaje de S32.
        val shown = unchecked.withLocalSafeFallback(origin, destination, Fallback(null))
        assertEquals(RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, "2026-12-07T21:21:35+00:00", noSafeRoute = true), shown)

        // Caso 2: ruta parcial entra a Santa Cruz -> la API devuelve motor=grafo cosido con coberturaParcial=true.
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))
        maps.enqueue(osrmOk())
        api.enqueue(
            rutaJson(
                """{"motor":"grafo","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","sinCoberturaIncidentes":true,"coberturaParcial":true,"punto":"destino",""" +
                    """"ruta":{"geometria":{"type":"LineString","coordinates":[[-63.1821,-17.7834],[-63.16,-17.80],[-63.126,-17.832]]},"distanciaM":11200.0,"duracionS":990.0,"tramos":[]}}"""
            )
        )

        val stitched = repository.route(origin, destination) as RouteOutcome.Found
        assertEquals("grafo", stitched.motor)
        assertTrue(stitched.verified)
        assertTrue(stitched.withoutIncidentCoverage)
        assertTrue(stitched.partialCoverage)
        assertEquals(RouteMessages.partialCoverage("destino"), stitched.coverageWarning)
        assertEquals(listOf(LatLon(-17.7834, -63.1821), LatLon(-17.80, -63.16), LatLon(-17.832, -63.126)), stitched.geometry)
    }

    /** S32 (gap 3): si falla el segundo pedido (el cosido), la línea de OSRM nunca se muestra sin revisarla en el teléfono. */
    @Test
    fun whenTheStitchRequestFailsTheOsrmLineOnlyGoesThroughTheLocalCheck() = runTest {
        for (failure in listOf(
            MockResponse().setResponseCode(503).setBody(problemJson(503, "motor")),
            MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START),
            MockResponse().setResponseCode(500).setBody(problemJson(500, "error")),
        )) {
            api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))
            maps.enqueue(osrmOk())
            api.enqueue(failure)

            val outcome = repository.route(origin, destination)

            assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.noSafeRoute && outcome.uncheckedOsrm != null)
            val checked = RouteOutcome.Found(osrmPoints, "osrm", 9860.2, 855.1, null, false, withoutIncidentCoverage = true, offline = OfflineCalculation("2026-12-10T12:00:00+00:00"))
            val local = Fallback(null, stitched = checked)
            assertEquals(checked, outcome.withLocalSafeFallback(origin, destination, local))
            assertEquals(listOf(osrmPoints), local.stitchedWith.map { it.geometry })
            val none = outcome.withLocalSafeFallback(origin, destination, Fallback(null))
            assertTrue(none.toString(), none is RouteOutcome.Error && none.noSafeRoute && none.message == RouteMessages.NO_SAFE_ROUTE)
        }
    }

    /** S32, contrato C8: 409 `SinRutaSegura` → sin ruta y el mensaje; nunca OSRM. */
    @Test
    fun aSinRutaSeguraConflictShowsNoRouteAndNeverAsksOsrm() = runTest {
        val conflict = MockResponse().setResponseCode(409).setHeader("Content-Type", "application/problem+json")
            .setBody("""{"type":"about:blank","title":"Sin ruta segura","status":409,"detail":"${RouteMessages.NO_SAFE_ROUTE}","codigo":"SinRutaSegura"}""")
        api.enqueue(conflict)

        val outcome = repository.route(origin, destination)

        assertEquals(RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, noSafeRoute = true), outcome)
        assertEquals(409, (outcome as RouteOutcome.Error).status)
        assertNull(outcome.uncheckedOsrm)
        assertEquals(0, maps.requestCount)
        val local = Fallback(RouteOutcome.Found(osrmPoints, "grafo", 1.0, 1.0, null, false))
        assertEquals(outcome, outcome.withLocalSafeFallback(origin, destination, local))
        assertEquals(0, local.routes)

        // También en el segundo pedido (el cosido): sin ruta, sin línea de OSRM.
        api.enqueue(rutaJson("""{"motor":"grafo","resultado":"FueraDeRed","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"punto":"destino","nearest_cm":41000}"""))
        maps.enqueue(osrmOk())
        api.enqueue(conflict)
        val second = repository.route(origin, destination)
        assertTrue(second.toString(), second is RouteOutcome.Error && second.noSafeRoute && second.uncheckedOsrm == null)
        assertEquals(RouteMessages.NO_SAFE_ROUTE, (second as RouteOutcome.Error).message)
        assertEquals(
            "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.",
            RouteMessages.NO_SAFE_ROUTE,
        )
    }

    /** S32: la API contesta «Ruta» por OSRM sin geometría propia en el primer pedido: tampoco se muestra sin revisar. */
    @Test
    fun anApiOsrmAnswerWithoutGeometryIsNotShownUnchecked() = runTest {
        api.enqueue(rutaJson("""{"motor":"osrm","resultado":"Ruta","fechaInstantaneaOsm":"2026-12-07T21:21:35+00:00","ruta":null,"sinCoberturaIncidentes":false}"""))
        maps.enqueue(osrmOk())

        val outcome = repository.route(origin, destination)

        assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.noSafeRoute && outcome.uncheckedOsrm != null)
    }

    /**
     * S32, caso de producción: origen fuera de la red, la API no responde y OSRM entra a la cobertura pasando junto a una
     * calle bloqueada guardada en la copia. Con copia: tramo de adentro con el motor local; sin copia: ninguna ruta.
     */
    @Test
    fun theProductionCaseNeverShowsTheRawOsrmLine() = runTest {
        api.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        maps.enqueue(MockResponse().setBody(S32Case.osrmResponse()))

        val outcome = repository.route(S32Case.origin, S32Case.destination)
        assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.unreachable)
        assertTrue(BlockCrossing.crosses((outcome as RouteOutcome.Error).uncheckedOsrm!!.geometry, listOf(S32Case.blockedTramo)))

        val at = OfflineCalculation("2026-12-10T12:00:00+00:00")
        val network = object : LocalNetwork {
            override fun inNetwork(p: LatLon) = p.lat > S32Case.NETWORK_SOUTH_LAT
            override fun freePoint(p: LatLon) = p.takeIf(::inNetwork)
            override suspend fun route(from: LatLon, to: LatLon): RouteOutcome =
                if (!inNetwork(from)) RouteOutcome.OutsideNetwork("origen", 400_000, null, false, at)
                else RouteOutcome.Found(listOf(from, LatLon(-17.80, -63.18), to), "grafo", 15_000.0, 900.0, null, false, offline = at)
        }
        val withCopy = object : OfflineRouteFallback {
            override suspend fun route(origin: LatLon, destination: LatLon) = network.route(origin, destination)
            override suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found) =
                OfflineStitch.resolve(origin, destination, osrm, network, listOf(S32Case.blockedTramo), at, null)
        }

        val shown = outcome.withLocalSafeFallback(S32Case.origin, S32Case.destination, withCopy) as RouteOutcome.Found
        assertEquals("grafo", shown.motor)
        assertTrue(shown.partialCoverage)
        assertFalse(BlockCrossing.crosses(shown.geometry, listOf(S32Case.blockedTramo)))

        val withoutCopy = outcome.withLocalSafeFallback(S32Case.origin, S32Case.destination, Fallback(null))
        assertTrue(withoutCopy.toString(), withoutCopy is RouteOutcome.Error && withoutCopy.noSafeRoute)
    }

    @Test
    fun preferGraphSendsPreferirGrafoFlag() = runTest {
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

    /** S32 (gaps 1 y 2): sin API (sin red, 502, 503 o 504) se calcula en el teléfono; nunca se muestra OSRM sin revisar. */
    @Test
    fun unreachableApiUsesTheLocalEngineAndNeverTheRawOsrmLine() = runTest {
        api.enqueue(MockResponse().setResponseCode(503).setBody(problemJson(503, "sin grafo")))
        maps.enqueue(osrmOk())
        val offlineRoute = RouteOutcome.Found(listOf(origin, destination), "grafo", 9100.0, 810.0, null, false)

        val online = repository.route(origin, destination)
        assertTrue(online is RouteOutcome.Error && online.unreachable && online.uncheckedOsrm != null)

        // Si el motor local (Rust) encontró ruta, se usa esa (tiene restricciones).
        val viaLocal = online.withLocalSafeFallback(origin, destination, Fallback(offlineRoute))
        assertEquals(offlineRoute, viaLocal)

        // Sin copia (ninguna cuenta la tiene todavía): ninguna ruta, con el mensaje de S32. Nunca OSRM.
        val noCopy = online.withLocalSafeFallback(origin, destination, Fallback(null))
        assertEquals(RouteOutcome.Error(RouteMessages.NO_SAFE_ROUTE, unreachable = true, noSafeRoute = true), noCopy)
        assertEquals(503, (noCopy as RouteOutcome.Error).status)

        // Fuera de la red local: la línea de OSRM pasa por la revisión del teléfono; si no se puede revisar, nada.
        val outside = RouteOutcome.OutsideNetwork("origen", 50_000, null, false)
        val notChecked = online.withLocalSafeFallback(origin, destination, Fallback(outside))
        assertTrue(notChecked.toString(), notChecked is RouteOutcome.Error && notChecked.noSafeRoute)
        val checked = RouteOutcome.Found(osrmPoints, "osrm", 9860.2, 855.1, null, false, withoutIncidentCoverage = true)
        val local = Fallback(outside, stitched = checked)
        assertEquals(checked, online.withLocalSafeFallback(origin, destination, local))
        assertEquals(listOf(osrmPoints), local.stitchedWith.map { it.geometry })

        // El motor local falló: tampoco hay línea de OSRM.
        val failed = online.withLocalSafeFallback(origin, destination, Fallback(RouteOutcome.Error("motor")))
        assertTrue(failed.toString(), failed is RouteOutcome.Error && failed.noSafeRoute)
    }

    @Test
    fun apiErrorsKeepTheirDetail() = runTest {
        val detail = "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos."
        api.enqueue(MockResponse().setResponseCode(503).setBody(problemJson(503, detail)))
        maps.enqueue(osrmOk())

        // 503: la API no puede rutear ahora; el equipo calcula en el teléfono con la copia sin conexión (D43).
        assertEquals(RouteOutcome.Error(detail, osrmUnavailable = false, unreachable = true), repository.route(origin, destination))
    }

    @Test
    fun withoutConnectionToTheApiTheErrorIsMarkedUnreachable() = runTest {
        api.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        maps.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))
        assertEquals(
            RouteOutcome.Error(com.visordatossig.alerta.network.ApiMessages.NETWORK, osrmUnavailable = true, unreachable = true),
            repository.route(origin, destination),
        )

        for (code in listOf(502, 504)) {
            api.enqueue(MockResponse().setResponseCode(code))
            maps.enqueue(osrmOk())
            assertTrue("$code", (repository.route(origin, destination) as RouteOutcome.Error).unreachable)
        }
    }

    @Test
    fun answersOfTheApiAreNotUnreachable() = runTest {
        for (code in listOf(400, 401, 403, 429, 500)) {
            api.enqueue(MockResponse().setResponseCode(code).setBody(problemJson(code, "detalle $code")))
            assertEquals(RouteOutcome.Error("detalle $code", osrmUnavailable = false), repository.route(origin, destination))
            assertEquals(0, maps.requestCount)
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
