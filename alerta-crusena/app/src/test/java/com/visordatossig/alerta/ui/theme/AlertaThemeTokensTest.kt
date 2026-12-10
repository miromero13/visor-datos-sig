package com.visordatossig.alerta.ui.theme

import androidx.compose.ui.graphics.Color
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S22 (T45a): claro = «Turno en una pantalla» (design/alerta-crucena-movil-cuadrillas/02, :root);
 * oscuro = «Radar de calle» (design/alerta-crucena-movil-ciudadana/01, :root). Valores copiados de los tableros.
 */
class AlertaThemeTokensTest {

    @Test
    fun `esquema claro con los tokens de Turno`() {
        val c = alertaColorScheme(oscuro = false)
        assertEquals(Color(0xFFFFFFFF), c.background)   // --bg
        assertEquals(Color(0xFFFFFFFF), c.surface)      // --bg
        assertEquals(Color(0xFFF3F5F8), c.surfaceVariant) // --surf
        assertEquals(Color(0xFFE6EAF0), c.surfaceContainerHigh) // --surf2
        assertEquals(Color(0xFF101418), c.onBackground) // --tx
        assertEquals(Color(0xFF101418), c.onSurface)    // --tx
        assertEquals(Color(0xFF4A5361), c.onSurfaceVariant) // --mut
        assertEquals(Color(0xFF1D4ED8), c.primary)      // --acc
        assertEquals(Color(0xFFFFFFFF), c.onPrimary)    // --onacc
        assertEquals(Color(0xFFE3EAFC), c.primaryContainer) // --acc-soft
        assertEquals(Color(0xFFB42318), c.error)        // --red
        assertEquals(Color(0xFFFFFFFF), c.onError)      // --onred
        assertEquals(Color(0xFFFDE8E6), c.errorContainer) // --red-soft
        assertEquals(Color(0xFF6B7481), c.outline)      // --line-strong
        assertEquals(Color(0xFFC5CCD6), c.outlineVariant) // --line
    }

    @Test
    fun `esquema oscuro con los tokens de Radar`() {
        val c = alertaColorScheme(oscuro = true)
        assertEquals(Color(0xFF070B10), c.background)   // --bg
        assertEquals(Color(0xFF0F1620), c.surface)      // --panel
        assertEquals(Color(0xFF16202C), c.surfaceVariant) // --panel2
        assertEquals(Color(0xFFE9F0F7), c.onBackground) // --text
        assertEquals(Color(0xFFE9F0F7), c.onSurface)    // --text
        assertEquals(Color(0xFFA3B3C3), c.onSurfaceVariant) // --muted
        assertEquals(Color(0xFF4FF0C4), c.primary)      // --acc (menta)
        assertEquals(Color(0xFF03221A), c.onPrimary)    // --on-acc
        assertEquals(Color(0xFFFF7A7A), c.error)        // --danger
        assertEquals(Color(0xFF2A394A), c.outlineVariant) // --line
    }

    @Test
    fun `tokens propios del claro`() {
        val a = AlertaColors.Claro
        assertFalse(a.oscuro)
        assertEquals(Color(0xFF15803D), a.exito)        // --ok
        assertEquals(Color(0xFFE3F4E8), a.exitoSuave)   // --ok-soft
        assertEquals(Color(0xFFFFF1CC), a.aviso)        // --warnbg
        assertEquals(Color(0xFF6B3A00), a.onAviso)      // --warntx
        assertEquals(Color(0xFFC2410C), a.foco)         // --focus
        assertEquals(Color(0xFFC2410C), a.reporte)      // --focus (02 no tiene --haz)
        assertEquals(Color(0xFFF3F5F8), a.panel)        // --surf
        assertEquals(Color(0xFFC5CCD6), a.panelBorde)   // --line
        assertEquals(Color(0xFFFFFFFF).copy(alpha = 0.92f), a.chipMapa) // .attr rgba(255,255,255,.92)
        assertEquals(Color(0xFF101418), a.onChipMapa)   // .attr color var(--tx)
    }

    @Test
    fun `tokens propios del oscuro`() {
        val a = AlertaColors.Oscuro
        assertTrue(a.oscuro)
        assertEquals(Color(0xFFFF9A4A), a.reporte)      // --haz (naranja)
        assertEquals(Color(0xFF86E08A), a.exito)        // --ok
        assertEquals(Color(0xFFFFE066), a.foco)         // --focus
        assertEquals(Color(0xFF2A1D10), a.aviso)        // .banner.warn background
        assertEquals(Color(0xFFFFD9B0), a.onAviso)      // .banner.warn color
        assertEquals(Color(0xFF0F1620), a.panel)        // --panel
        assertEquals(Color(0xFF2A394A), a.panelBorde)   // --line
        assertEquals(Color(0xFF0F1620).copy(alpha = 0.9f), a.vidrio) // .search rgba(15,22,32,.9)
        assertEquals(Color(0xFF070B10).copy(alpha = 0.82f), a.chipMapa) // .attr rgba(7,11,16,.82)
        assertEquals(Color(0xFFC3CFDB), a.onChipMapa)   // .attr color
    }

    @Test
    fun `texto del boton de tema`() {
        assertEquals("Cambiar a modo claro", BotonTemaTextos.descripcion(oscuro = true))
        assertEquals("Cambiar a modo oscuro", BotonTemaTextos.descripcion(oscuro = false))
    }
}
