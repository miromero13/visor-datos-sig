package com.visordatossig.alerta.roles

import com.visordatossig.alerta.testing.MemoryStorage
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** S27: modo de inicio por rol, el último modo elegido a mano por cuenta y el aviso único de la sección de cuadrilla. */
class ModePreferencesTest {

    private val storage = MemoryStorage()
    private val prefs = ModePreferences(storage)

    @Test
    fun withoutAManualChoiceTheStartModeFollowsTheRolePriority() {
        assertEquals(Mode.Cuadrilla, prefs.startMode(ACCOUNT, modesFor(listOf("Ciudadano", "Cuadrilla"))))
        assertEquals(Mode.Ciudadano, prefs.startMode(ACCOUNT, modesFor(listOf("Ciudadano"))))
        assertNull(prefs.startMode(ACCOUNT, emptyList()))
    }

    @Test
    fun aManualChoiceIsRememberedPerAccountAndSurvivesARestart() {
        val modes = modesFor(listOf("Ciudadano", "Cuadrilla"))
        prefs.rememberManualChoice(ACCOUNT, Mode.Ciudadano)

        // Otra instancia sobre el mismo almacenamiento: es lo que pasa al volver a abrir la app.
        val again = ModePreferences(storage)
        assertEquals(Mode.Ciudadano, again.startMode(ACCOUNT, modes))
        // Otra cuenta en el mismo teléfono no hereda la elección.
        assertEquals(Mode.Cuadrilla, again.startMode(OTHER, modes))
    }

    @Test
    fun aRememberedModeWhoseRoleWasRemovedFallsBackAndIsForgotten() {
        prefs.rememberManualChoice(ACCOUNT, Mode.Validador)

        // GET /api/cuentas/yo ya no trae Validador: se vuelve a la prioridad por rol.
        assertEquals(Mode.Cuadrilla, prefs.startMode(ACCOUNT, modesFor(listOf("Ciudadano", "Cuadrilla"))))
        assertNull(prefs.remembered(ACCOUNT))
        // Si después le devuelven el rol, no reaparece la elección vieja.
        assertEquals(Mode.Cuadrilla, prefs.startMode(ACCOUNT, modesFor(listOf("Ciudadano", "Validador", "Cuadrilla"))))
    }

    @Test
    fun anUnknownStoredValueIsIgnored() {
        storage.put(ModePreferences.modeKey(ACCOUNT), "Supervisor")
        assertNull(prefs.remembered(ACCOUNT))
        assertEquals(Mode.Ciudadano, prefs.startMode(ACCOUNT, modesFor(listOf("Ciudadano"))))
    }

    @Test
    fun theCuadrillaHintIsShownOnlyOncePerAccountWhenLandingInCuadrilla() {
        val modes = modesFor(listOf("Ciudadano", "Cuadrilla"))

        assertTrue(prefs.takeCuadrillaHint(ACCOUNT, Mode.Cuadrilla, modes))
        assertFalse(prefs.takeCuadrillaHint(ACCOUNT, Mode.Cuadrilla, modes))
        assertFalse(ModePreferences(storage).takeCuadrillaHint(ACCOUNT, Mode.Cuadrilla, modes))
        assertTrue(prefs.takeCuadrillaHint(OTHER, Mode.Cuadrilla, modes))
    }

    @Test
    fun theHintIsNotSpentOutsideCuadrillaNorWhenThereIsNoCiudadanoToSwitchTo() {
        assertFalse(prefs.takeCuadrillaHint(ACCOUNT, Mode.Ciudadano, modesFor(listOf("Ciudadano", "Cuadrilla"))))
        assertFalse(prefs.takeCuadrillaHint(ACCOUNT, Mode.Cuadrilla, modesFor(listOf("Cuadrilla"))))
        // Sigue disponible para la primera vez que entre a Cuadrilla con Ciudadano.
        assertTrue(prefs.takeCuadrillaHint(ACCOUNT, Mode.Cuadrilla, modesFor(listOf("Ciudadano", "Cuadrilla"))))
    }

    @Test
    fun theHintCopyIsExact() {
        assertEquals("Entraste a tu sección de cuadrilla. Podés cambiar a Ciudadano desde el menú.", ModePreferences.CUADRILLA_HINT)
        assertEquals("alerta_preferencias", ModePreferences.PREFS)
    }

    private companion object {
        const val ACCOUNT = "8b0c3a51-1111-4c8e-9f00-000000000001"
        const val OTHER = "8b0c3a51-1111-4c8e-9f00-000000000002"
    }
}
