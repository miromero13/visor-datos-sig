package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.ui.components.CategoriaColores
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Radar de calle (S22): panel de incidentes de la vista, selector del botón «Reportar» y colores por categoría. */
class RadarModelTest {

    private val centro = LatLon(-17.7834, -63.1821)

    private fun incidente(id: String, lat: Double, lon: Double, tipo: String? = "Calle anegada", estado: String? = "Validado") =
        PublicIncident(id, lat, lon, tipo, "AguaDrenaje", estado, derivadoA = null, vigenteHasta = null)

    @Test
    fun theSheetListsTheIncidentsClosestToTheMapCenterFirst() {
        val lejos = incidente("lejos", -17.80, -63.1821)   // ~1,85 km al sur
        val cerca = incidente("cerca", -17.7860, -63.1821) // ~290 m
        val medio = incidente("medio", -17.7934, -63.1821) // ~1,1 km

        val items = RadarModel.items(listOf(lejos, cerca, medio), centro)

        assertEquals(listOf("cerca", "medio", "lejos"), items.map { it.incident.id })
        assertEquals(listOf("a 289 m", "a 1,1 km", "a 1,8 km"), items.map { it.distancia })
    }

    @Test
    fun withoutACenterTheApiOrderIsKeptAndNoDistanceIsShown() {
        val a = incidente("a", -17.80, -63.18)
        val b = incidente("b", -17.78, -63.18)

        val items = RadarModel.items(listOf(a, b), center = null)

        assertEquals(listOf("a", "b"), items.map { it.incident.id })
        assertEquals(listOf<String?>(null, null), items.map { it.distancia })
    }

    @Test
    fun eachRowShowsTheTypeAndWhatTheApiSaysAboutIt() {
        val validado = incidente("v", -17.7834, -63.1821).copy(vigenteHasta = "2026-12-09T22:00:00+00:00")
        val derivado = incidente("d", -17.7834, -63.1821, tipo = null, estado = "Derivado").copy(derivadoA = "Derivado a la Alcaldía")

        val items = RadarModel.items(listOf(validado, derivado), center = null)

        assertEquals("Calle anegada", items[0].titulo)
        assertEquals("Validado · vigente hasta 09/12/2026 18:00", items[0].detalle)
        assertEquals("Incidente", items[1].titulo)
        assertEquals("Derivado a la Alcaldía", items[1].detalle)
    }

    @Test
    fun theSheetHeaderCountsTheIncidentsOfTheView() {
        assertEquals("Sin incidentes validados en esta zona", RadarModel.header(0))
        assertEquals("1 incidente validado en esta zona", RadarModel.header(1))
        assertEquals("4 incidentes validados en esta zona", RadarModel.header(4))
    }

    @Test
    fun theSheetCyclesAndSnapsToTheClosestSize() {
        assertEquals(SheetSize.Half, SheetSize.Peek.next())
        assertEquals(SheetSize.Full, SheetSize.Half.next())
        assertEquals(SheetSize.Peek, SheetSize.Full.next())
        assertEquals(SheetSize.Peek, SheetSize.snap(heightDp = 150f, fullDp = 600f))
        assertEquals(SheetSize.Half, SheetSize.snap(heightDp = 400f, fullDp = 600f))
        assertEquals(SheetSize.Full, SheetSize.snap(heightDp = 560f, fullDp = 600f))
    }

    @Test
    fun thePickerOffersTheCatalogueTypesGroupedByCategoryInItsOrder() {
        val anegada = TipoIncidente(1, "CalleAnegada", "Calle anegada")
        val sumidero = TipoIncidente(2, "SumideroTapado", "Sumidero tapado")
        val cable = TipoIncidente(13, "CableCaido", "Cable caído", muestraAvisoSeguridad = true)
        val catalogo = CatalogoData(
            listOf(
                CategoriaIncidente("AguaDrenaje", "Agua y drenaje", listOf(anegada, sumidero)),
                CategoriaIncidente("ServiciosLimpieza", "Servicios y limpieza", emptyList()),
                CategoriaIncidente("Riesgo", "Riesgo", listOf(cable)),
            )
        )

        val sections = ReportPicker.sections(catalogo)

        assertEquals(listOf("Agua y drenaje", "Riesgo"), sections.map { it.nombre })
        assertEquals(listOf(listOf(1, 2), listOf(13)), sections.map { s -> s.tipos.map { it.idTipo } })
        assertEquals(emptyList<PickerSection>(), ReportPicker.sections(null))
        assertEquals(650L, ReportPicker.HOLD_MS)
    }

    @Test
    fun everyCategoryHasItsOwnColourInEachThemeAndUnknownOnesFallBack() {
        for (oscuro in listOf(false, true)) {
            val colores = CategoriaColores.CONOCIDAS.map { CategoriaColores.argb(it, oscuro) }
            assertEquals(colores.size, colores.toSet().size)
            assertEquals(CategoriaColores.argb(null, oscuro), CategoriaColores.argb("OtraCategoria", oscuro))
            assertNull(colores.firstOrNull { it == CategoriaColores.argb(null, oscuro) })
        }
        CategoriaColores.CONOCIDAS.forEach { assertNotEquals(CategoriaColores.argb(it, false), CategoriaColores.argb(it, true)) }
    }
}
