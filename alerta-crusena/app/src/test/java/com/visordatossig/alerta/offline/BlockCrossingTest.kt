package com.visordatossig.alerta.offline

import com.visordatossig.alerta.nav.NavFixtures.A
import com.visordatossig.alerta.nav.NavFixtures.B
import com.visordatossig.alerta.nav.NavFixtures.C
import com.visordatossig.alerta.nav.NavFixtures.L
import com.visordatossig.alerta.nav.NavFixtures.offset
import com.visordatossig.alerta.testing.S32Case
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S32: la línea de OSRM se revisa en el teléfono contra los tramos bloqueados de la copia, con la regla de la API
 * (`CruceRestricciones`): cruza el interior de un tramo bloqueado, o corre junto a él (a 15 m o menos, casi paralela).
 */
class BlockCrossingTest {

    @Test
    fun theProductionOsrmLineRunsAlongTheBlockedStreet() {
        assertTrue(BlockCrossing.crosses(S32Case.osrm, listOf(S32Case.blockedTramo)))
    }

    @Test
    fun aBlockedStreetFarFromTheLineDoesNotCount() {
        val far = S32Case.blockedTramo.map { offset(it, 0.0, -300.0) }
        assertFalse(BlockCrossing.crosses(S32Case.osrm, listOf(far)))
        assertFalse(BlockCrossing.crosses(S32Case.osrm, emptyList()))
    }

    @Test
    fun crossingTheInteriorOfABlockedSegmentCounts() {
        // Tramo de 100 m de oeste a este que la línea A→B corta por la mitad.
        val across = listOf(offset(A, 100.0, -50.0), offset(A, 100.0, 50.0))
        assertTrue(BlockCrossing.crosses(L, listOf(across)))
    }

    @Test
    fun goingStraightThroughACornerOfAPerpendicularBlockedStreetDoesNotCount() {
        // La calle bloqueada sale de la esquina B hacia el este; la ruta sigue derecho al norte por la esquina.
        val side = listOf(B, offset(B, 0.0, 100.0))
        assertFalse(BlockCrossing.crosses(listOf(A, B, offset(B, 200.0, 0.0)), listOf(side)))
    }

    @Test
    fun aParallelStreetWithinTheToleranceCountsAndOneBeyondItDoesNot() {
        val near = listOf(offset(A, 50.0, 10.0), offset(A, 150.0, 10.0))
        val beyond = listOf(offset(A, 50.0, 20.0), offset(A, 150.0, 20.0))
        assertTrue(BlockCrossing.crosses(L, listOf(near)))
        assertFalse(BlockCrossing.crosses(L, listOf(beyond)))
        assertEquals(15.0, BlockCrossing.TOLERANCE_M, 0.0)
        assertFalse(BlockCrossing.crosses(listOf(A, C), emptyList()))
    }
}
