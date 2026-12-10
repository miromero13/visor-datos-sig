package com.visordatossig.alerta.ui.theme

import androidx.compose.ui.graphics.Color

/**
 * Claro: `:root` de design/alerta-crucena-movil-cuadrillas/02-turno-en-una-pantalla.html («Turno en una pantalla»).
 * Cada valor lleva al lado la variable CSS de donde sale.
 */
object Turno {
    val Bg = Color(0xFFFFFFFF)          // --bg
    val Surf = Color(0xFFF3F5F8)        // --surf
    val Surf2 = Color(0xFFE6EAF0)       // --surf2
    val Line = Color(0xFFC5CCD6)        // --line
    val LineStrong = Color(0xFF6B7481)  // --line-strong
    val Tx = Color(0xFF101418)          // --tx
    val Mut = Color(0xFF4A5361)         // --mut
    val Acc = Color(0xFF1D4ED8)         // --acc
    val AccSoft = Color(0xFFE3EAFC)     // --acc-soft
    val OnAcc = Color(0xFFFFFFFF)       // --onacc
    val Red = Color(0xFFB42318)         // --red
    val RedSoft = Color(0xFFFDE8E6)     // --red-soft
    val OnRed = Color(0xFFFFFFFF)       // --onred
    val OnRedSoft = Color(0xFF5C0F09)   // .note-card.err color
    val Ok = Color(0xFF15803D)          // --ok
    val OkSoft = Color(0xFFE3F4E8)      // --ok-soft
    val WarnBg = Color(0xFFFFF1CC)      // --warnbg
    val WarnTx = Color(0xFF6B3A00)      // --warntx
    val WarnLine = Color(0xFFE9C46A)    // .rain border
    val Focus = Color(0xFFC2410C)       // --focus
    val MapBg = Color(0xFFEEF1F4)       // --map-bg
    val Attr = Color(0xFFFFFFFF).copy(alpha = 0.92f) // .attr background rgba(255,255,255,.92)
}

/**
 * Oscuro: `:root` de design/alerta-crucena-movil-ciudadana/01-radar-de-calle.html («Radar de calle»); [Info] sale de
 * 03-manos-libres.html (--info), que no tiene equivalente en el 01.
 */
object Radar {
    val Bg = Color(0xFF070B10)          // --bg
    val Panel = Color(0xFF0F1620)       // --panel
    val Panel2 = Color(0xFF16202C)      // --panel2
    val Line = Color(0xFF2A394A)        // --line
    val LineStrong = Color(0xFF3A4B60)  // input.txt / .banner border
    val Text = Color(0xFFE9F0F7)        // --text
    val Muted = Color(0xFFA3B3C3)       // --muted
    val Acc = Color(0xFF4FF0C4)         // --acc (menta)
    val OnAcc = Color(0xFF03221A)       // --on-acc
    val AccSoft = Color(0xFF14262A)     // .item.sel background
    val Haz = Color(0xFFFF9A4A)         // --haz (naranja de reporte)
    val Danger = Color(0xFFFF7A7A)      // --danger
    val DangerSoft = Color(0xFF2B1414)  // .banner.err background
    val OnDangerSoft = Color(0xFFFFD0D0) // .banner.err color
    val Ok = Color(0xFF86E08A)          // --ok
    val Focus = Color(0xFFFFE066)       // --focus
    val WarnBg = Color(0xFF2A1D10)      // .banner.warn background
    val WarnTx = Color(0xFFFFD9B0)      // .banner.warn color
    val WarnLine = Color(0xFF6B4A1C)    // .banner.warn border
    val Glass = Color(0xFF0F1620).copy(alpha = 0.9f)  // .search / .brand rgba(15,22,32,.9)
    val Attr = Color(0xFF070B10).copy(alpha = 0.82f)  // .attr rgba(7,11,16,.82)
    val OnAttr = Color(0xFFC3CFDB)      // .attr color
    val Info = Color(0xFF5CC8FF)        // 03 --info
}
