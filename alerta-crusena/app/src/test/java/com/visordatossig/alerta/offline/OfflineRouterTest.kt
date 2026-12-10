package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.LineaGeoJson
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.testing.HostEngine
import com.visordatossig.alerta.testing.MutableClock
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.time.Instant

/** Ruta en el teléfono con alerta-core (UniFFI, motor real en la JVM) y la copia guardada. */
class OfflineRouterTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val store by lazy { OfflineCopyStore(temp.newFolder("copia")) }

    private val bloqueo by lazy {
        V39Cases.load(HostEngine.fixtureNames()) { HostEngine.fixture(it) }.single { it.id == "puntos-bloqueo-astar" }
    }

    private fun commit(case: V39Case, restricciones: List<RestriccionVigente>) {
        val file = store.newDownloadFile().apply { writeBytes(case.graphBytes) }
        store.commit(
            OfflineCopy(case.grafo, "2026-12-09T15:00:00Z", restricciones, V39Cases.GENERADO_EN, "2026-12-09T15:00:00Z"),
            file,
        )
    }

    private fun router(t: Long, case: V39Case) =
        AlertaCoreOfflineRouter(store, MutableClock(Instant.ofEpochSecond(t)), OfflineRouteOptions(case.maxSnapCm), Dispatchers.Unconfined)

    @Test
    fun theOptionsAreTheOnesOfPostApiRutas() {
        assertEquals(OfflineRouteOptions(maxSnapCm = 25_000u), OfflineRouteOptions.API)
    }

    @Test
    fun withoutACopyThereIsNoOfflineRoute() = runBlocking {
        val router = AlertaCoreOfflineRouter(store, MutableClock(Instant.EPOCH))
        assertEquals(OfflineRouteResult.NoCopy, router.route(LatLon(-17.78, -63.18), LatLon(-17.8, -63.2)))
    }

    @Test
    fun theOfflineRouteAvoidsTheStoredBlockedSegments() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, case.restricciones.restricciones)

        val result = router(case.t, case).route(case.origin, case.destination)

        assertEquals(OfflineRouteResult.Computed(case.api), result)
        val tramos = ((result as OfflineRouteResult.Computed).outcome as RouteOutcome.Found).tramos.map { it.idTramo }
        assertFalse(2L in tramos)
        assertFalse(32L in tramos)
        assertEquals(OfflineCalculation(V39Cases.GENERADO_EN), result.outcome.offline)
    }

    @Test
    fun withoutStoredRestrictionsTheRouteGoesThroughTheSegment() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, emptyList())

        val outcome = (router(case.t, case).route(case.origin, case.destination) as OfflineRouteResult.Computed).outcome

        assertNotEquals(case.api, outcome)
        assertTrue(2L in (outcome as RouteOutcome.Found).tramos.map { it.idTramo })
    }

    @Test
    fun restrictionsThatEndedBeforeNowAreNotApplied() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, case.restricciones.restricciones)
        val unrestricted = run {
            val other = OfflineCopyStore(temp.newFolder("sin-restricciones"))
            val file = other.newDownloadFile().apply { writeBytes(case.graphBytes) }
            other.commit(OfflineCopy(case.grafo, "x", emptyList(), V39Cases.GENERADO_EN, "x"), file)
            AlertaCoreOfflineRouter(other, MutableClock(Instant.ofEpochSecond(20)), OfflineRouteOptions(case.maxSnapCm), Dispatchers.Unconfined)
                .route(case.origin, case.destination)
        }

        // Las restricciones del caso valen de 0 a 10 s: a los 20 s ya no cuentan.
        assertEquals(unrestricted, router(20, case).route(case.origin, case.destination))
    }

    @Test
    fun aCorruptStoredGraphIsAnExplicitFailure() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, emptyList())
        store.graphFile(store.current()!!).writeBytes(ByteArray(case.graphBytes.size))

        assertEquals(
            OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED),
            router(case.t, case).route(case.origin, case.destination),
        )
    }

    /** S32: geometría de prueba para los bloqueos del caso (lejos de la red del caso). */
    private fun withGeometry(r: List<RestriccionVigente>) =
        r.map { it.copy(geometria = LineaGeoJson(coordinates = listOf(listOf(10.0, 10.0), listOf(10.001, 10.0)))) }

    @Test
    fun stitchingWithBothPointsInTheNetworkIsTheEngineRoute() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, withGeometry(case.restricciones.restricciones))
        val candidate = RouteOutcome.Found(listOf(case.origin, case.destination), "osrm", 1.0, 1.0, null, false, verified = false)

        assertEquals(OfflineRouteResult.Computed(case.api), router(case.t, case).stitch(case.origin, case.destination, candidate))
    }

    @Test
    fun anOsrmLineOutsideTheNetworkIsCheckedAgainstTheStoredBlocks() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, withGeometry(case.restricciones.restricciones))
        val far = listOf(LatLon(-10.0, 20.0), LatLon(-10.0, 20.01))
        val candidate = RouteOutcome.Found(far, "osrm", 1100.0, 80.0, null, false, verified = false)

        val outcome = (router(case.t, case).stitch(far.first(), far.last(), candidate) as OfflineRouteResult.Computed).outcome as RouteOutcome.Found

        assertEquals(far, outcome.geometry)
        assertTrue(outcome.verified)
        assertEquals(OfflineCalculation(V39Cases.GENERADO_EN), outcome.offline)
        assertFalse(router(case.t, case).crossesBlock(far))
        assertTrue(router(case.t, case).crossesBlock(listOf(LatLon(10.0, 10.0005), LatLon(10.0, 10.002))))
    }

    @Test
    fun withoutTheGeometryOfAnActiveBlockNothingCanBeChecked() = runBlocking {
        HostEngine.assume()
        val case = bloqueo
        commit(case, case.restricciones.restricciones)
        val candidate = RouteOutcome.Found(listOf(case.origin, case.destination), "osrm", 1.0, 1.0, null, false, verified = false)

        assertEquals(
            OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED),
            router(case.t, case).stitch(case.origin, case.destination, candidate),
        )
    }
}
