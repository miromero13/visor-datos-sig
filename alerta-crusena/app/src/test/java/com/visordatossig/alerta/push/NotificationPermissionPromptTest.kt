package com.visordatossig.alerta.push

import com.visordatossig.alerta.testing.MemoryStorage
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Android 13+: el permiso de avisos se explica y se pide una sola vez después de entrar (S28). */
class NotificationPermissionPromptTest {

    private val storage = MemoryStorage()
    private val prompt = NotificationPermissionPrompt(storage)

    @Test
    fun asksOnAndroid13WithFirebaseWhenNotGrantedAndNeverAsked() {
        assertTrue(prompt.shouldAsk(configured = true, sdkInt = 33, granted = false))
        assertTrue(prompt.shouldAsk(configured = true, sdkInt = 35, granted = false))
    }

    @Test
    fun doesNotAskWithoutFirebaseBeforeAndroid13OrWhenAlreadyGranted() {
        assertFalse(prompt.shouldAsk(configured = false, sdkInt = 35, granted = false))
        assertFalse(prompt.shouldAsk(configured = true, sdkInt = 32, granted = false))
        assertFalse(prompt.shouldAsk(configured = true, sdkInt = 35, granted = true))
    }

    @Test
    fun afterAnswerOrDismissItIsNotAskedAgainEvenAfterARestart() {
        prompt.markAsked()
        assertFalse(prompt.shouldAsk(configured = true, sdkInt = 35, granted = false))
        assertFalse(NotificationPermissionPrompt(storage).shouldAsk(configured = true, sdkInt = 35, granted = false))
    }

    @Test
    fun theRationaleIsInVoseo() {
        assertEquals("¿Te avisamos en este teléfono?", NotificationPermissionTexts.TITLE)
        assertTrue(NotificationPermissionTexts.BODY.contains("Activá los avisos"))
        assertTrue(NotificationPermissionTexts.BODY.contains("«Avisos en este teléfono»"))
        assertEquals("Activar avisos", NotificationPermissionTexts.ALLOW)
        assertEquals("Ahora no", NotificationPermissionTexts.LATER)
    }
}
