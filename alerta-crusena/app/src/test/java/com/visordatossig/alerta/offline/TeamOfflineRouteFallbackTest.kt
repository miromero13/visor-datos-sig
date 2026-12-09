package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.cuenta
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Solo el equipo calcula en el teléfono; la ciudadanía nunca usa la copia (ni la tiene). */
class TeamOfflineRouteFallbackTest {

    private val origin = LatLon(-17.78, -63.18)
    private val destination = LatLon(-17.80, -63.20)
    private val found = RouteOutcome.NoRoute("2026-12-07T21:21:35+00:00", false, OfflineCalculation("2026-12-09T15:00:00+00:00"))

    private class FakeRouter(private val answer: OfflineRouteResult) : OfflineRouter {
        var calls = 0
        override suspend fun route(origin: LatLon, destination: LatLon): OfflineRouteResult { calls++; return answer }
    }

    private fun session(vararg roles: String) = MemorySessionStore(ApiSession("a", "r", null, cuenta(*roles)))

    @Test
    fun citizensAndSignedOutAccountsNeverRouteOffline() = runBlocking {
        val router = FakeRouter(OfflineRouteResult.Computed(found))
        assertNull(TeamOfflineRouteFallback(session("Ciudadano"), router).route(origin, destination))
        assertNull(TeamOfflineRouteFallback(MemorySessionStore(null), router).route(origin, destination))
        assertEquals(0, router.calls)
    }

    @Test
    fun theTeamGetsTheOfflineRoute() = runBlocking {
        for (role in listOf("Validador", "Cuadrilla", "Administrador")) {
            val router = FakeRouter(OfflineRouteResult.Computed(found))
            assertEquals(found, TeamOfflineRouteFallback(session("Ciudadano", role), router).route(origin, destination))
            assertEquals(1, router.calls)
        }
    }

    @Test
    fun withoutACopyTheTeamSeesTheNoCopyMessage() = runBlocking {
        assertEquals(
            RouteOutcome.Error(OfflineCopyMessages.NO_COPY),
            TeamOfflineRouteFallback(session("Cuadrilla"), FakeRouter(OfflineRouteResult.NoCopy)).route(origin, destination),
        )
        assertEquals(
            RouteOutcome.Error(OfflineRouteMessages.ENGINE_FAILED),
            TeamOfflineRouteFallback(session("Cuadrilla"), FakeRouter(OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)))
                .route(origin, destination),
        )
    }
}
