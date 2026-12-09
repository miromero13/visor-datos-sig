package com.visordatossig.alerta.push

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Estado de los avisos en «Avisos en este teléfono». */
class PushStatusTest {

    private val device = PushDeviceStore.Device("dddddddd-0000-4000-8000-000000000001", "cuenta", avisosPendientes = false)

    @Test
    fun aBuildWithoutFirebaseSaysPushIsNotConfigured() {
        val status = pushStatus(configured = false, notificationsAllowed = true, device = device)

        assertEquals("Avisos push no configurados", status.title)
        assertEquals(PushMessages.NOT_CONFIGURED_DETAIL, status.detail)
        assertFalse(status.canChange)
    }

    @Test
    fun blockedNotificationsAskToTurnThemOn() {
        val status = pushStatus(configured = true, notificationsAllowed = false, device = device)

        assertEquals(PushMessages.BLOCKED, status.title)
        assertEquals(PushMessages.BLOCKED_DETAIL, status.detail)
        assertTrue(status.canChange)
    }

    @Test
    fun beforeTheServerAnswersThePhoneIsBeingRegistered() {
        assertEquals(PushMessages.REGISTERING, pushStatus(configured = true, notificationsAllowed = true, device = null).title)
    }

    @Test
    fun aRegisteredPhoneSaysNoticesAreOn() {
        val status = pushStatus(configured = true, notificationsAllowed = true, device = device)

        assertEquals(PushMessages.ACTIVE, status.title)
        assertEquals(PushMessages.ACTIVE_DETAIL, status.detail)
        assertTrue(status.canChange)
    }
}
