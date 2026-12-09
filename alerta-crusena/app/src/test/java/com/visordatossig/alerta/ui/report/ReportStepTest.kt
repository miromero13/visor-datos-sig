package com.visordatossig.alerta.ui.report

import com.visordatossig.alerta.network.AvisoSeguridad
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.report.SubmitOutcome
import com.visordatossig.alerta.route.LatLon
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Orden del reporte (Etapa 6): elegir Riesgo muestra el aviso de seguridad antes del formulario. */
class ReportStepTest {

    private val anegada = TipoIncidente(1, "CalleAnegada", "Calle anegada", "Bloqueo", 6)
    private val cable = TipoIncidente(13, "CableCaido", "Cable caído", "Bloqueo", 24, true, muestraAvisoSeguridad = true)
    private val agua = CategoriaIncidente("AguaDrenaje", "Agua y drenaje", listOf(anegada))
    private val riesgo = CategoriaIncidente("Riesgo", "Riesgo", listOf(cable))
    private val catalog = CatalogoData(listOf(agua, riesgo), AvisoSeguridad("Aviso", emptyList(), false))
    private val base = ReportUi(catalog = catalog, catalogLoading = false)

    @Test
    fun riesgoShowsTheNoticeRightAfterChoosingTheCategory() {
        assertEquals(ReportStep.Category, base.step)
        val chosen = base.copy(categoria = riesgo)
        assertEquals(ReportStep.Safety, chosen.step)
        assertEquals(ReportStep.Type, chosen.copy(safetyAcknowledged = true).step)
        assertEquals(ReportStep.Form, chosen.copy(safetyAcknowledged = true, tipo = cable).step)
    }

    @Test
    fun otherCategoriesGoStraightToTheTypes() {
        assertEquals(ReportStep.Type, base.copy(categoria = agua).step)
        assertEquals(ReportStep.Form, base.copy(categoria = agua, tipo = anegada).step)
    }

    @Test
    fun aTypeWithItsOwnNoticeAlsoStopsBeforeTheForm() {
        val special = anegada.copy(muestraAvisoSeguridad = true)
        assertEquals(ReportStep.Safety, base.copy(categoria = agua.copy(tipos = listOf(special)), tipo = special).step)
    }

    @Test
    fun sendingNeedsATypeAndALocation() {
        val form = base.copy(categoria = agua, tipo = anegada)
        assertFalse(form.canSubmit)
        assertTrue(form.copy(location = LatLon(-17.78, -63.18)).canSubmit)
        assertFalse(form.copy(location = LatLon(-17.78, -63.18), processingPhoto = true).canSubmit)
    }

    @Test
    fun sentOrQueuedReportsShowTheDoneStepButARejectionKeepsTheForm() {
        val form = base.copy(categoria = agua, tipo = anegada, location = LatLon(-17.78, -63.18))
        assertEquals(ReportStep.Done, form.copy(result = SubmitOutcome.Sent("AC-1")).step)
        assertEquals(ReportStep.Done, form.copy(result = SubmitOutcome.Queued("sin red")).step)
        assertEquals(ReportStep.Form, form.copy(error = "Elegí un tipo de incidente del catálogo.").step)
    }
}
