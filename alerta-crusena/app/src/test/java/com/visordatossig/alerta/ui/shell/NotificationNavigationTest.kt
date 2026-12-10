package com.visordatossig.alerta.ui.shell

import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.modesFor
import org.junit.Assert.assertEquals
import org.junit.Test

/** Tocar un aviso lleva a la pantalla que corresponde (S28): orden → cuadrilla, estado de reporte → mis reportes, zona → mapa. */
class NotificationNavigationTest {

    private val all = modesFor(listOf("Ciudadano", "Validador", "Cuadrilla", "Administrador"))

    @Test
    fun aCrewOrderOpensTheCrewSectionAndLetsItOpenThatOrder() {
        val target = NotificationTarget.OrdenAsignada(ORDEN, ID)
        assertEquals(Mode.Cuadrilla, target.mode())
        // La carcasa no lo descarta: el modo Cuadrilla lo consume al abrir esa orden.
        assertEquals(NotificationNavigation(navigateTo = Mode.Cuadrilla, consume = false), notificationNavigation(target, all, Mode.Ciudadano))
        assertEquals(NotificationNavigation(navigateTo = null, consume = false), notificationNavigation(target, all, Mode.Cuadrilla))
    }

    @Test
    fun aCrewOrderForAnAccountWithoutCrewModeIsDiscarded() {
        val citizen = modesFor(listOf("Ciudadano"))
        assertEquals(
            NotificationNavigation(navigateTo = null, consume = true),
            notificationNavigation(NotificationTarget.OrdenAsignada(ORDEN, ID), citizen, Mode.Ciudadano),
        )
    }

    @Test
    fun aReportStateChangeOpensMyReportsInCitizenModeAndLetsThatScreenConsumeIt() {
        val target = NotificationTarget.CambioEstadoReporte(ID)
        assertEquals(NotificationNavigation(navigateTo = Mode.Ciudadano, consume = false), notificationNavigation(target, all, Mode.Cuadrilla))
    }

    @Test
    fun aZoneAlertOpensTheMap() {
        val rain = NotificationTarget.AlertaLluvia("12")
        assertEquals(Mode.Ciudadano, rain.mode())
        assertEquals(NotificationNavigation(navigateTo = Mode.Ciudadano, consume = true), notificationNavigation(rain, all, Mode.Cuadrilla))
        val near = NotificationTarget.IncidenteCerca(ID)
        assertEquals(NotificationNavigation(navigateTo = Mode.Ciudadano, consume = false), notificationNavigation(near, all, Mode.Validador))
    }

    @Test
    fun aTargetForAModeTheAccountLacksIsDiscarded() {
        val crewOnly = modesFor(listOf("Cuadrilla"))
        assertEquals(NotificationNavigation(navigateTo = null, consume = true), notificationNavigation(NotificationTarget.ReportePendiente(ID), crewOnly, Mode.Cuadrilla))
        assertEquals(NotificationNavigation(navigateTo = null, consume = true), notificationNavigation(NotificationTarget.AlertaLluvia("3"), crewOnly, Mode.Cuadrilla))
    }

    @Test
    fun theValidatorInboxStillConsumesItsOwnTarget() {
        assertEquals(
            NotificationNavigation(navigateTo = Mode.Validador, consume = false),
            notificationNavigation(NotificationTarget.ReportePendiente(ID), all, Mode.Ciudadano),
        )
    }

    private companion object {
        const val ID = "0f8fad5b-d9cb-469f-a165-70867728950e"
        const val ORDEN = "7c9e6679-7425-40de-944b-e07fc1f90ae7"
    }
}
