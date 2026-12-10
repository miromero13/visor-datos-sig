package com.visordatossig.alerta.ui.modes

import org.junit.Assert.assertEquals
import org.junit.Test

/**
 * L31: el reporte (y las demás pantallas completas del modo Ciudadano) tienen su propia barra superior; la carcasa
 * oculta la suya mientras se muestran, así nunca hay dos barras.
 */
class CiudadanoPaneTest {
    @Test
    fun onlyTheMapKeepsTheShellBars() {
        assertEquals(
            mapOf(
                CiudadanoPane.Map to false,
                CiudadanoPane.Report to true,
                CiudadanoPane.MyReports to true,
                CiudadanoPane.Places to true,
            ),
            CiudadanoPane.entries.associateWith { it.ownsTopBar },
        )
    }

    /** La búsqueda de destino cubre el mapa con su propia barra (volver, título y tema): un solo botón de tema. */
    @Test
    fun theDestinationSearchHidesTheShellBar() {
        assertEquals(true, shellTopBarHidden(CiudadanoPane.Map, searchOpen = true))
        assertEquals(false, shellTopBarHidden(CiudadanoPane.Map, searchOpen = false))
        CiudadanoPane.entries.filter { it != CiudadanoPane.Map }.forEach { pane ->
            assertEquals(true, shellTopBarHidden(pane, searchOpen = false))
            assertEquals(true, shellTopBarHidden(pane, searchOpen = true))
        }
    }
}
