package com.visordatossig.alerta.roles

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ModesTest {

    @Test
    fun eachModeAppearsOnlyWithItsRole() {
        assertEquals(listOf(Mode.Ciudadano), modesFor(listOf("Ciudadano")))
        assertEquals(listOf(Mode.Validador), modesFor(listOf("Validador")))
        assertEquals(listOf(Mode.Cuadrilla), modesFor(listOf("Cuadrilla")))
        assertEquals(listOf(Mode.Administrador), modesFor(listOf("Administrador")))
    }

    @Test
    fun modesFollowAFixedOrderRegardlessOfTheApiOrder() {
        assertEquals(
            listOf(Mode.Ciudadano, Mode.Validador, Mode.Cuadrilla, Mode.Administrador),
            modesFor(listOf("Administrador", "Cuadrilla", "Ciudadano", "Validador")),
        )
    }

    @Test
    fun unknownRolesAreIgnoredAndCaseAndSpacesDoNotMatter() {
        assertEquals(listOf(Mode.Validador), modesFor(listOf(" validador ", "Supervisor", "")))
        assertEquals(emptyList<Mode>(), modesFor(emptyList()))
        assertEquals(listOf(Mode.Cuadrilla), modesFor(listOf("Cuadrilla", "CUADRILLA")))
    }

    @Test
    fun startModeIsCiudadanoWhenPresentOtherwiseTheFirstTeamMode() {
        assertEquals(Mode.Ciudadano, defaultMode(modesFor(listOf("Cuadrilla", "Ciudadano"))))
        assertEquals(Mode.Validador, defaultMode(modesFor(listOf("Administrador", "Validador"))))
        assertNull(defaultMode(emptyList()))
    }

    @Test
    fun routesAreDistinct() {
        assertEquals(Mode.entries.size, Mode.entries.map { it.route }.toSet().size)
    }
}
