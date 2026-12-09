package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.RouteFormat
import java.util.Locale

/** Textos de «Copia sin conexión» (voseo). */
data class OfflineCopyStatusText(val title: String, val lines: List<String>)

object OfflineCopyTexts {
    const val MENU = "Copia sin conexión"
    const val REFRESH = "Actualizar ahora"
    const val EXPLANATION =
        "Para calcular la ruta segura sin señal, este teléfono guarda la red vial y las restricciones vigentes. " +
            "Con conexión se actualiza sola cada 30 minutos."

    fun status(state: OfflineCopyState): OfflineCopyStatusText {
        val copy = state.copy
        val lines = mutableListOf<String>()
        val title = if (copy == null) {
            lines += "Con conexión se descarga sola. También podés tocar «Actualizar ahora»."
            "Todavía no hay copia sin conexión en este teléfono"
        } else {
            val g = copy.grafo
            lines += "Red vial: archivo ${g.idArchivoGrafo}, instantánea ${g.idInstantanea} (formato ${g.versionFormato}" +
                (g.versionMotor.takeIf { it.isNotBlank() }?.let { ", $it" } ?: "") + ")"
            RouteFormat.snapshot(g.fechaInstantaneaOsm)?.let { lines += it }
            RouteFormat.restrictionsAt(copy.restriccionesAl)?.let { lines += "$it (${count(copy.restricciones.size)})" }
            lines += "Tamaño: ${size(g.tamanoBytes)}"
            RouteFormat.dateTime(copy.grafoDescargadoEn)?.let { lines += "Red vial descargada el $it" }
            RouteFormat.dateTime(copy.restriccionesDescargadasEn)?.let { lines += "Restricciones descargadas el $it" }
            "Copia sin conexión lista"
        }
        if (state.running) lines += "Actualizando…"
        else state.lastError?.let { lines += "No se actualizó: $it" }
        return OfflineCopyStatusText(title, lines)
    }

    private fun count(n: Int): String = when (n) {
        0 -> "sin restricciones"
        1 -> "1 restricción"
        else -> "$n restricciones"
    }

    /** «644 B», «12,3 KB», «2,8 MB» (múltiplos de 1000). */
    fun size(bytes: Long): String = when {
        bytes < 1_000 -> "$bytes B"
        bytes < 1_000_000 -> decimal(bytes / 1_000.0) + " KB"
        else -> decimal(bytes / 1_000_000.0) + " MB"
    }

    private fun decimal(v: Double): String = String.format(Locale.ROOT, "%.1f", v).replace('.', ',')
}
