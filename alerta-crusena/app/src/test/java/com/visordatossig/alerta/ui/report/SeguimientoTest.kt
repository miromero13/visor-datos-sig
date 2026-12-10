package com.visordatossig.alerta.ui.report

import com.visordatossig.alerta.network.Derivacion
import com.visordatossig.alerta.network.ReportePropio
import org.junit.Assert.assertEquals
import org.junit.Test

/** Seguimiento (S22, pantalla 03): píldora y riel con los estados reales de `GET /api/incidentes/mios`, sin simulador. */
class SeguimientoTest {

    private fun reporte(estado: String, derivadoA: Derivacion? = null) =
        ReportePropio("r1", "AC-K7Q2", estado = estado, fechaReporte = "2026-12-09T21:26:00+00:00", derivadoA = derivadoA)

    private fun rail(s: Seguimiento) = s.pasos.map { it.titulo to it.estado }

    @Test
    fun aPendingReportIsAtTheFirstStep() {
        val s = Seguimiento.of(reporte("Pendiente"))
        assertEquals("Pendiente", s.pill)
        assertEquals(TonoEstado.Aviso, s.tono)
        assertEquals(
            listOf("Recibido" to PasoEstado.Actual, "Publicado en el mapa" to PasoEstado.Pendiente, "Resuelto" to PasoEstado.Pendiente),
            rail(s),
        )
        assertEquals("Enviado el 09/12/2026 17:26", s.pasos[0].detalle)
    }

    @Test
    fun validatedAndDerivedReportsArePublished() {
        val validado = Seguimiento.of(reporte("Validado"))
        assertEquals(TonoEstado.Acento, validado.tono)
        assertEquals(
            listOf("Recibido" to PasoEstado.Hecho, "Validado" to PasoEstado.Actual, "Resuelto" to PasoEstado.Pendiente),
            rail(validado),
        )

        val derivado = Seguimiento.of(reporte("Derivado", Derivacion(nombre = "Alcaldía")))
        assertEquals("Derivado a Alcaldía", derivado.pill)
        assertEquals(TonoEstado.Acento, derivado.tono)
        assertEquals("Derivado a Alcaldía" to PasoEstado.Actual, rail(derivado)[1])
    }

    @Test
    fun resolvedCompletesTheRail() {
        val s = Seguimiento.of(reporte("Resuelto"))
        assertEquals(TonoEstado.Exito, s.tono)
        assertEquals(
            listOf("Recibido" to PasoEstado.Hecho, "Publicado en el mapa" to PasoEstado.Hecho, "Resuelto" to PasoEstado.Actual),
            rail(s),
        )
    }

    @Test
    fun otherOutcomesEndTheRailWhereTheyHappened() {
        assertEquals(
            listOf("Recibido" to PasoEstado.Hecho, "Publicado en el mapa" to PasoEstado.Hecho, "Venció" to PasoEstado.Actual),
            rail(Seguimiento.of(reporte("Expirado"))),
        )
        assertEquals(listOf("Recibido" to PasoEstado.Hecho, "No se publicó" to PasoEstado.Actual), rail(Seguimiento.of(reporte("Rechazado"))))
        assertEquals(listOf("Recibido" to PasoEstado.Hecho, "Fusionado" to PasoEstado.Actual), rail(Seguimiento.of(reporte("Fusionado"))))
        assertEquals(TonoEstado.Neutro, Seguimiento.of(reporte("Expirado")).tono)
        assertEquals(TonoEstado.Peligro, Seguimiento.of(reporte("Rechazado")).tono)
        assertEquals(TonoEstado.Info, Seguimiento.of(reporte("Fusionado")).tono)
    }

    @Test
    fun anUnknownStateIsShownAsTheApiSendsIt() {
        val s = Seguimiento.of(reporte("EnRevision").copy(fechaReporte = null))
        assertEquals("EnRevision", s.pill)
        assertEquals(TonoEstado.Neutro, s.tono)
        assertEquals(listOf("Recibido" to PasoEstado.Hecho, "EnRevision" to PasoEstado.Actual), rail(s))
        assertEquals(null, s.pasos[0].detalle)
    }
}
