package com.visordatossig.alerta.places

import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.route.Place
import org.junit.Assert.assertEquals
import org.junit.Test

/** PT-24: los lugares guardados aparecen como destinos rápidos de «¿A dónde vas?». */
class SavedDestinationsTest {

    private val casa = LugarGuardado("a1", "Casa", -17.78, -63.18, true)
    private val trabajo = LugarGuardado("a2", "Trabajo en el Plan 3000", -17.83, -63.12, false)
    private val colegio = LugarGuardado("a3", "Colegio Ñandú", -17.75, -63.20, true)

    @Test
    fun withoutTextEverySavedPlaceIsOfferedInTheServerOrder() {
        assertEquals(
            listOf(
                Place("lugar:a1", "Casa", -17.78, -63.18),
                Place("lugar:a2", "Trabajo en el Plan 3000", -17.83, -63.12),
                Place("lugar:a3", "Colegio Ñandú", -17.75, -63.20),
            ),
            savedDestinations(listOf(casa, trabajo, colegio), "  "),
        )
    }

    @Test
    fun theTextFiltersByNameIgnoringCaseAndAccents() {
        assertEquals(listOf("Trabajo en el Plan 3000"), savedDestinations(listOf(casa, trabajo, colegio), "plan").map { it.label })
        assertEquals(listOf("Colegio Ñandú"), savedDestinations(listOf(casa, trabajo, colegio), "nandu").map { it.label })
        assertEquals(emptyList<Place>(), savedDestinations(listOf(casa, trabajo, colegio), "aeropuerto"))
    }
}
