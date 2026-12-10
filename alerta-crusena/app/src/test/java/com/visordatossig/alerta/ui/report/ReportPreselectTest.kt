package com.visordatossig.alerta.ui.report

import com.visordatossig.alerta.network.AvisoSeguridad
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Test

/**
 * Mantener presionado «Reportar» (S22): el tipo elegido en el selector abre el formulario con ese tipo; Riesgo sigue
 * pasando por el aviso de seguridad. Descripción de hasta 280 caracteres, con contador.
 */
class ReportPreselectTest {

    private val anegada = TipoIncidente(1, "CalleAnegada", "Calle anegada", "Bloqueo", 6)
    private val cable = TipoIncidente(13, "CableCaido", "Cable caído", "Bloqueo", 24, true, muestraAvisoSeguridad = true)
    private val agua = CategoriaIncidente("AguaDrenaje", "Agua y drenaje", listOf(anegada))
    private val riesgo = CategoriaIncidente("Riesgo", "Riesgo", listOf(cable))
    private val base = ReportUi(catalog = CatalogoData(listOf(agua, riesgo), AvisoSeguridad("Aviso")), catalogLoading = false)

    @Test
    fun aPickedTypeGoesStraightToTheForm() {
        val ui = base.withTipo(1)
        assertEquals(agua, ui.categoria)
        assertEquals(anegada, ui.tipo)
        assertEquals(ReportStep.Form, ui.step)
    }

    @Test
    fun aPickedRiskTypeStillShowsTheSafetyNoticeFirst() {
        val ui = base.withTipo(13)
        assertEquals(ReportStep.Safety, ui.step)
        assertEquals(ReportStep.Form, ui.copy(safetyAcknowledged = true).step)
    }

    @Test
    fun anUnknownTypeOrNoCatalogueLeavesTheFormAsItWas() {
        assertSame(base, base.withTipo(99))
        val sinCatalogo = ReportUi()
        assertSame(sinCatalogo, sinCatalogo.withTipo(1))
    }

    @Test
    fun theDescriptionIsCutAt280Characters() {
        assertEquals(280, ReportCopy.DESCRIPCION_MAX)
        assertEquals("a".repeat(280), ReportCopy.limitarDescripcion("a".repeat(300)))
        assertEquals("corta", ReportCopy.limitarDescripcion("corta"))
        assertEquals("12/280", ReportCopy.contador("el agua sube"))
    }
}
