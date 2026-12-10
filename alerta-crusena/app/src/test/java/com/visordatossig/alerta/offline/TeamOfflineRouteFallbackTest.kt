package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S32: toda cuenta con sesión (ciudadanía incluida) calcula en el teléfono con la copia sin conexión
 * ([CopyOfflineRouteFallback]); sin copia no hay ruta local.
 */
class TeamOfflineRouteFallbackTest {

    private val origin = LatLon(-17.78, -63.18)
    private val destination = LatLon(-17.80, -63.20)
    private val found = RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", false, OfflineCalculation("2026-12-09T15:00:00+00:00"))
    private val candidate = RouteOutcome.Found(listOf(origin, destination), "osrm", 3000.0, 300.0, null, false, verified = false)

    private class FakeRouter(private val answer: OfflineRouteResult, private val blocked: Boolean = false) : OfflineRouter {
        var calls = 0
        var stitches = 0
        override suspend fun route(origin: LatLon, destination: LatLon): OfflineRouteResult { calls++; return answer }
        override suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): OfflineRouteResult { stitches++; return answer }
        override suspend fun crossesBlock(line: List<LatLon>): Boolean = blocked
    }

    @Test
    fun anyAccountGetsTheOfflineRouteFromTheCopy() = runBlocking {
        val router = FakeRouter(OfflineRouteResult.Computed(found))
        val fallback = CopyOfflineRouteFallback(router)

        assertEquals(found, fallback.route(origin, destination))
        assertEquals(found, fallback.stitch(origin, destination, candidate))
        assertEquals(1, router.calls)
        assertEquals(1, router.stitches)
    }

    @Test
    fun withoutACopyThereIsNoLocalRoute() = runBlocking {
        val fallback = CopyOfflineRouteFallback(FakeRouter(OfflineRouteResult.NoCopy))
        assertNull(fallback.route(origin, destination))
        assertNull(fallback.stitch(origin, destination, candidate))
        val failed = CopyOfflineRouteFallback(FakeRouter(OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)))
        assertEquals(RouteOutcome.Error(OfflineRouteMessages.ENGINE_FAILED), failed.route(origin, destination))
    }

    @Test
    fun theCurrentLineIsCheckedAgainstTheStoredBlocks() = runBlocking {
        assertTrue(CopyOfflineRouteFallback(FakeRouter(OfflineRouteResult.NoCopy, blocked = true)).crossesBlock(listOf(origin, destination)))
    }
}
