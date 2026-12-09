package com.visordatossig.alerta.ui

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.visordatossig.alerta.network.NumeroEmergencia
import com.visordatossig.alerta.report.SafetyMessages
import com.visordatossig.alerta.report.SafetyNotice
import com.visordatossig.alerta.ui.report.SafetyNoticeCard
import com.visordatossig.alerta.ui.theme.AlertaTheme
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** V28/P13: el aviso de Riesgo nunca muestra números sin verificar. */
@RunWith(AndroidJUnit4::class)
class SafetyNoticeCardTest {

    @get:Rule
    val compose = createComposeRule()

    @Test
    fun unverifiedNumbersAreReplacedByThePendingNotice() {
        var continued = false
        compose.setContent {
            AlertaTheme { SafetyNoticeCard(SafetyNotice(SafetyMessages.DEFAULT_TEXT, emptyList(), numbersPending = true)) { continued = true } }
        }

        compose.onNodeWithText(SafetyMessages.DEFAULT_TEXT).assertIsDisplayed()
        compose.onNodeWithText(SafetyMessages.NUMBERS_PENDING).assertIsDisplayed()
        compose.onNodeWithText("Entendido, seguir con el reporte").performClick()
        assertTrue(continued)
    }

    @Test
    fun verifiedNumbersAreListed() {
        compose.setContent {
            AlertaTheme { SafetyNoticeCard(SafetyNotice("Aviso", listOf(NumeroEmergencia("Prueba", "123")), numbersPending = false)) {} }
        }

        compose.onNodeWithText("Prueba: 123").assertIsDisplayed()
    }
}
