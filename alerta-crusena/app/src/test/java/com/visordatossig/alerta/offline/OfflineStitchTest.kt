package com.visordatossig.alerta.offline

import com.visordatossig.alerta.nav.RouteLine
import com.visordatossig.alerta.nav.NavFixtures.offset
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.testing.S32Case
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S32 sin conexión: con origen o destino fuera de la red, la línea de OSRM solo se usa afuera; el tramo de adentro lo
 * calcula el motor del teléfono con las restricciones guardadas (como `RuteoHibrido` de la API). Lo que queda de OSRM se
 * revisa contra los tramos bloqueados: si pasa por uno, no se muestra ninguna ruta.
 */
class OfflineStitchTest {

    private val at = OfflineCalculation("2026-12-10T12:00:00+00:00")
    private val snapshot = "2026-12-07T21:21:35+00:00"

    /** Desvío del motor (fake) por el este, lejos del tramo bloqueado (que está en -63.216). */
    private fun detour(from: LatLon, to: LatLon) = listOf(from, LatLon(-17.80, -63.18), to)

    private inner class FakeNetwork(
        private val inside: (LatLon) -> Boolean = { it.lat > S32Case.NETWORK_SOUTH_LAT },
        private val answer: (LatLon, LatLon) -> RouteOutcome = { a, b ->
            RouteOutcome.Found(detour(a, b), "grafo", 15_000.0, 900.0, snapshot, false, offline = at)
        },
    ) : LocalNetwork {
        val routed = mutableListOf<Pair<LatLon, LatLon>>()
        override fun inNetwork(p: LatLon) = inside(p)
        override fun freePoint(p: LatLon) = p.takeIf(inside)
        override suspend fun route(from: LatLon, to: LatLon): RouteOutcome { routed += from to to; return answer(from, to) }
    }

    private val osrmCandidate = RouteOutcome.Found(
        S32Case.osrm, "osrm", 17_268.6, 1_071.0, null, false,
        withoutIncidentCoverage = true, verified = false,
    )

    private fun resolve(network: LocalNetwork, blocked: List<List<LatLon>> = listOf(S32Case.blockedTramo), candidate: RouteOutcome.Found = osrmCandidate) =
        runBlocking { OfflineStitch.resolve(S32Case.origin, S32Case.destination, candidate, network, blocked, at, snapshot) }

    @Test
    fun theProductionCaseUsesTheLocalEngineInsideCoverageAndNeverTheRawOsrmLine() {
        val network = FakeNetwork()

        val found = resolve(network) as RouteOutcome.Found

        // Entra a la red en el primer punto de OSRM al norte de -17.84 y desde ahí calcula el motor hasta el destino.
        val (entry, exit) = network.routed.single()
        assertTrue(entry.lat > S32Case.NETWORK_SOUTH_LAT)
        assertEquals(S32Case.destination, exit)
        assertEquals("grafo", found.motor)
        assertTrue(found.verified)
        assertTrue(found.partialCoverage)
        assertTrue(found.withoutIncidentCoverage)
        assertEquals(RouteMessages.partialCoverage("origen"), found.coverageWarning)
        assertEquals(at, found.offline)
        assertEquals(S32Case.origin.lat, found.geometry.first().lat, 1e-3)
        assertEquals(S32Case.destination, found.geometry.last())
        assertFalse("la ruta mostrada no pasa por la calle bloqueada", BlockCrossing.crosses(found.geometry, listOf(S32Case.blockedTramo)))
        assertTrue(found.geometry.none { com.visordatossig.alerta.nav.Geo.distanceM(it, S32Case.block) < 200.0 })
    }

    @Test
    fun whenTheLocalEngineCannotRouteInsideNothingIsShown() {
        for (answer in listOf<RouteOutcome>(
            RouteOutcome.Error(OfflineRouteMessages.ENGINE_FAILED),
            RouteOutcome.OutsideNetwork("destino", 30_000, snapshot, false, at),
        )) {
            val outcome = resolve(FakeNetwork(answer = { _, _ -> answer }))
            assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.noSafeRoute)
            assertEquals(RouteMessages.NO_SAFE_ROUTE, (outcome as RouteOutcome.Error).message)
        }
    }

    @Test
    fun everyInsideWayBlockedIsNoRoute() {
        val outcome = resolve(FakeNetwork(answer = { _, _ -> RouteOutcome.NoRoute(snapshot, false, at) }))
        assertEquals(RouteOutcome.NoRoute(snapshot, false, at), outcome)
    }

    @Test
    fun anOsrmLineThatNeverEntersTheNetworkIsShownOnlyIfItAvoidsTheBlockedStreets() {
        val nowhere = FakeNetwork(inside = { false })

        // Pasa junto a la calle bloqueada: no se muestra.
        val crossing = resolve(nowhere)
        assertTrue(crossing.toString(), crossing is RouteOutcome.Error && crossing.noSafeRoute)

        // Lejos de todo bloqueo: se muestra, revisada, avisando que afuera no hay datos de cortes.
        val far = S32Case.blockedTramo.map { offset(it, 0.0, -300.0) }
        val shown = resolve(nowhere, listOf(far)) as RouteOutcome.Found
        assertEquals(S32Case.osrm, shown.geometry)
        assertEquals("osrm", shown.motor)
        assertTrue(shown.verified)
        assertTrue(shown.withoutIncidentCoverage)
        assertEquals(at, shown.offline)
        assertTrue(nowhere.routed.isEmpty())
    }

    @Test
    fun theOutsidePartOfOsrmIsCheckedToo() {
        // Un bloqueo justo sobre el tramo de OSRM que queda fuera de la red (antes de entrar): no se muestra nada.
        val line = RouteLine(S32Case.osrm)
        val blockedOutside = (970..1030 step 10).map { offset(line.pointAt(it.toDouble()), 0.0, -5.0) }
        assertTrue(blockedOutside.all { it.lat < S32Case.NETWORK_SOUTH_LAT })
        val outcome = resolve(FakeNetwork(), listOf(blockedOutside, S32Case.blockedTramo))
        assertTrue(outcome.toString(), outcome is RouteOutcome.Error && outcome.noSafeRoute)
    }

    @Test
    fun bothPointsInsideTheNetworkUseOnlyTheEngine() {
        val network = FakeNetwork(inside = { true })
        val found = resolve(network) as RouteOutcome.Found
        assertEquals(listOf(S32Case.origin to S32Case.destination), network.routed)
        assertEquals(detour(S32Case.origin, S32Case.destination), found.geometry)
        assertFalse(found.partialCoverage)
    }
}
