package com.visordatossig.alerta.ui.components

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CleaningServices
import androidx.compose.material.icons.filled.Report
import androidx.compose.material.icons.filled.Traffic
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material.icons.filled.WaterDrop
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector

/**
 * Color de cada categoría del catálogo (plan §3.1), igual en el mapa y en el panel del radar. En claro (`bright.json`)
 * son tonos oscuros que contrastan con el fondo claro del mapa; en oscuro (`dark.json`), los acentos del 01 «Radar de
 * calle», que se leen sobre el mapa oscuro.
 */
object CategoriaColores {
    val CONOCIDAS = listOf("AguaDrenaje", "TransitoVias", "ServiciosLimpieza", "Riesgo")

    fun argb(categoria: String?, oscuro: Boolean): Int = (if (oscuro) oscuros else claros)[categoria] ?: if (oscuro) OTRA_OSCURO else OTRA_CLARO

    fun color(categoria: String?, oscuro: Boolean): Color = Color(argb(categoria, oscuro))

    /** Borde de los puntos del mapa: separa el punto del fondo en cada estilo. */
    fun borde(oscuro: Boolean): Int = if (oscuro) 0xFF070B10.toInt() else 0xFFFFFFFF.toInt()

    private const val OTRA_CLARO = 0xFF4B524C.toInt()
    private const val OTRA_OSCURO = 0xFFA3B3C3.toInt()

    private val claros = mapOf(
        "AguaDrenaje" to 0xFF1F5FBF.toInt(),
        "TransitoVias" to 0xFFB23C00.toInt(),
        "ServiciosLimpieza" to 0xFF6B4E16.toInt(),
        "Riesgo" to 0xFFA3162B.toInt(),
    )

    private val oscuros = mapOf(
        "AguaDrenaje" to 0xFF5CC8FF.toInt(),
        "TransitoVias" to 0xFFFF9A4A.toInt(),
        "ServiciosLimpieza" to 0xFFE0C068.toInt(),
        "Riesgo" to 0xFFFF7A7A.toInt(),
    )

    fun icono(categoria: String?): ImageVector = when (categoria) {
        "AguaDrenaje" -> Icons.Filled.WaterDrop
        "TransitoVias" -> Icons.Filled.Traffic
        "ServiciosLimpieza" -> Icons.Filled.CleaningServices
        "Riesgo" -> Icons.Filled.Warning
        else -> Icons.Filled.Report
    }
}
