package com.visordatossig.alerta.push

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Datos de los mensajes de backend/docs/notificaciones.md: cada `tipo` arma su destino; lo inválido se ignora. */
class NotificationDeepLinkTest {

    @Test
    fun aCrewOrderCarriesTheOrderAndTheIncident() {
        // NotificacionService.MensajeOrdenAsignada: tipo, idOrden, idIncidente, prioridad.
        val data = mapOf("tipo" to "OrdenAsignada", "idOrden" to ORDEN, "idIncidente" to ID, "prioridad" to "Alta")
        assertEquals(NotificationTarget.OrdenAsignada(ORDEN, ID), NotificationTarget.from(data))
        assertNull(NotificationTarget.from(data + ("idOrden" to "no-es-un-id")))
        assertNull(NotificationTarget.from(data - "idOrden"))
    }

    @Test
    fun aRainAlertNeedsOnlyItsNumericId() {
        // NotificacionService.MensajeAlertaLluvia: tipo, idAlerta, nivel, categoria (sin idIncidente).
        val data = mapOf("tipo" to "AlertaLluvia", "idAlerta" to "42", "nivel" to "Naranja", "categoria" to "Agua y drenaje")
        val target = NotificationTarget.from(data)
        assertEquals(NotificationTarget.AlertaLluvia("42"), target)
        assertNull(target!!.idIncidente)
        assertNull(NotificationTarget.from(data + ("idAlerta" to "../x")))
        assertNull(NotificationTarget.from(data + ("idAlerta" to "0")))
        assertNull(NotificationTarget.from(data - "idAlerta"))
    }

    @Test
    fun theExistingTypesParseFromTheMessageDataToo() {
        assertEquals(NotificationTarget.IncidenteCerca(ID), NotificationTarget.from(mapOf("tipo" to "IncidenteCerca", "idIncidente" to ID, "idTipo" to "3")))
        assertEquals(NotificationTarget.CambioEstadoReporte(ID), NotificationTarget.from(mapOf("tipo" to "CambioEstadoReporte", "idIncidente" to ID, "estado" to "Validado")))
        assertEquals(NotificationTarget.ReportePendiente(ID), NotificationTarget.from(mapOf("tipo" to "ReportePendiente", "idIncidente" to ID)))
        assertNull(NotificationTarget.from(mapOf("idIncidente" to ID)))
    }

    @Test
    fun theTapIntentKeepsOnlyTheRoutingExtras() {
        // Con la app abierta, AlertaNotifications arma el intent: tienen que viajar idOrden e idAlerta, no el resto.
        val data = mapOf("tipo" to "OrdenAsignada", "idOrden" to ORDEN, "idIncidente" to ID, "prioridad" to "Alta", "idAlerta" to "1")
        assertEquals(
            mapOf("tipo" to "OrdenAsignada", "idIncidente" to ID, "idOrden" to ORDEN, "idAlerta" to "1"),
            NotificationTarget.routingExtras(data),
        )
        assertEquals(listOf("tipo", "idIncidente", "idOrden", "idAlerta"), NotificationTarget.ROUTING_EXTRAS)
    }

    private companion object {
        const val ID = "0f8fad5b-d9cb-469f-a165-70867728950e"
        const val ORDEN = "7c9e6679-7425-40de-944b-e07fc1f90ae7"
    }
}
