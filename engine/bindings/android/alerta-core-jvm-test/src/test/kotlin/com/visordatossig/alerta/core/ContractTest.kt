package com.visordatossig.alerta.core

import java.io.File
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.assertThrows
import org.junit.Test

/** Contrato del enlace Kotlin: errores explícitos, estados y cobertura de los casos. */
class ContractTest {
    private fun load(name: String) = Graph.fromBytes(File(EquivalenceTest.fixturesDir, name).readBytes())

    @Test
    fun suiteCoversAllCommittedFixtures() {
        val docs = EquivalenceTest.documents()
        assertEquals(4, docs.size)
        assertTrue(EquivalenceTest.cases().size >= 40)
        for ((_, doc) in docs) {
            val bytes = File(EquivalenceTest.fixturesDir, doc["graph"]!!.jsonPrimitive.content).readBytes()
            assertEquals(doc["graph_bytes"]!!.jsonPrimitive.long, bytes.size.toLong())
            Graph.fromBytes(bytes).use { g ->
                val info = g.info()
                assertEquals(doc["format_version"]!!.jsonPrimitive.long, info.formatVersion.toLong())
                assertEquals("test", info.engineVersion)
                assertEquals("ab".repeat(32), info.sourceSha256)
                assertTrue(doc["queries"]!!.jsonArray.isNotEmpty())
            }
        }
        assertFalse(engineVersion().isEmpty())
    }

    @Test
    fun invalidInputsAreTypedErrors() {
        assertThrows(AlertaException.Format::class.java) { Graph.fromBytes(byteArrayOf(1, 2, 3)) }
        load("dos_caminos.graph").use { g ->
            val e = assertThrows(AlertaException.UnknownNode::class.java) {
                g.routeNodes(50, 999_999, Algorithm.DIJKSTRA, null)
            }
            assertEquals(999_999L, e.osmId)
            assertThrows(AlertaException.InvalidRestriction::class.java) {
                g.restrictions(listOf(Restriction(60, RestrictionKind.Penalizacion(999u), 0, 10)), 5)
            }
        }
    }

    @Test
    fun restrictionsAreReusableAndBoundToTheirGraph() {
        val a = load("dos_caminos.graph")
        val b = load("dos_caminos.graph")
        val rs = a.restrictions(
            listOf(
                Restriction(60, RestrictionKind.Bloqueo, 0, 10),
                Restriction(777, RestrictionKind.Bloqueo, 0, 10),
            ),
            5,
        )
        assertEquals(listOf(777L), rs.unknownSegments())
        assertThrows(AlertaException.GraphMismatch::class.java) { b.routeNodes(50, 51, Algorithm.DIJKSTRA, rs) }
        repeat(2) {
            val r = a.routeNodes(50, 51, Algorithm.A_STAR, rs)
            assertTrue(r is RouteOutcome.Found)
            assertFalse(60L in (r as RouteOutcome.Found).route.segments)
        }
        listOf(rs, a, b).forEach { it.close() }
    }

    @Test
    fun pointsOffNetworkAreExplicitStates() {
        load("grilla.graph").use { g ->
            val far = Coord(-170_000_000, -630_000_000)
            val near = Coord(-177_800_200, -631_796_000)
            val s = g.snap(far, 5_000u)
            assertTrue(s is SnapOutcome.FueraDeRed)
            val nearest = (s as SnapOutcome.FueraDeRed).nearestCm
            assertNotNull(nearest)
            assertEquals(RouteOutcome.OrigenFueraDeRed(nearest), g.routePoints(far, near, 5_000u, Algorithm.DIJKSTRA, null))
            assertEquals(RouteOutcome.DestinoFueraDeRed(nearest), g.routePoints(near, far, 5_000u, Algorithm.DIJKSTRA, null))
            val same = g.routePoints(near, near, 5_000u, Algorithm.A_STAR, null) as RouteOutcome.Found
            val snapped = (g.snap(near, 5_000u) as SnapOutcome.Found).snap.snapped
            assertEquals(listOf(snapped), same.route.geometry)
            assertThrows(AlertaException.InvalidCoord::class.java) { g.snap(Coord(950_000_000, 0), 5_000u) }
            assertThrows(AlertaException.FueraDeRed::class.java) {
                g.accessibility(emptyList(), listOf(far), 5_000u, 9u, null)
            }
            assertThrows(AlertaException.InvalidArgument::class.java) {
                g.accessibility(listOf(1), emptyList(), 0u, 16u, null)
            }
        }
    }
}
