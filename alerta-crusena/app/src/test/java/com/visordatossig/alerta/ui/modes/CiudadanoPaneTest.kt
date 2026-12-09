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
}
