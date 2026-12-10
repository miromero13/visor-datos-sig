package com.visordatossig.alerta.ui.report

import com.visordatossig.alerta.network.ReportePropio
import com.visordatossig.alerta.report.estadoCiudadano
import com.visordatossig.alerta.route.RouteFormat

enum class PasoEstado { Hecho, Actual, Pendiente }

/** Tono de la píldora de estado; la pantalla lo traduce a colores del tema. */
enum class TonoEstado { Aviso, Acento, Exito, Peligro, Info, Neutro }

data class PasoSeguimiento(val titulo: String, val detalle: String?, val estado: PasoEstado)

/**
 * Seguimiento de un reporte propio (S22, pantalla 03): píldora y riel con el estado real de
 * `GET /api/incidentes/mios` (Pendiente, Validado, Derivado, Resuelto, Expirado, Rechazado, Fusionado). Solo se muestra
 * la fecha que la API manda (la del envío); no hay simulador ni horas inventadas.
 */
data class Seguimiento(val pill: String, val detalle: String, val tono: TonoEstado, val pasos: List<PasoSeguimiento>) {
    companion object {
        const val RECIBIDO = "Recibido"
        const val PUBLICADO = "Publicado en el mapa"
        const val RESUELTO = "Resuelto"

        fun of(report: ReportePropio): Seguimiento {
            val estado = estadoCiudadano(report.estado, report.derivadoA)
            val enviado = RouteFormat.dateTime(report.fechaReporte)?.let { "Enviado el $it" }
            fun recibido(e: PasoEstado) = PasoSeguimiento(RECIBIDO, enviado, e)
            val pasos = when (report.estado) {
                "Pendiente" -> listOf(
                    recibido(PasoEstado.Actual),
                    PasoSeguimiento(PUBLICADO, null, PasoEstado.Pendiente),
                    PasoSeguimiento(RESUELTO, null, PasoEstado.Pendiente),
                )
                "Validado", "Derivado" -> listOf(
                    recibido(PasoEstado.Hecho),
                    PasoSeguimiento(estado.titulo, estado.detalle.ifBlank { null }, PasoEstado.Actual),
                    PasoSeguimiento(RESUELTO, null, PasoEstado.Pendiente),
                )
                "Resuelto" -> listOf(
                    recibido(PasoEstado.Hecho),
                    PasoSeguimiento(PUBLICADO, null, PasoEstado.Hecho),
                    PasoSeguimiento(RESUELTO, estado.detalle.ifBlank { null }, PasoEstado.Actual),
                )
                "Expirado" -> listOf(
                    recibido(PasoEstado.Hecho),
                    PasoSeguimiento(PUBLICADO, null, PasoEstado.Hecho),
                    PasoSeguimiento(estado.titulo, estado.detalle.ifBlank { null }, PasoEstado.Actual),
                )
                else -> listOf(
                    recibido(PasoEstado.Hecho),
                    PasoSeguimiento(estado.titulo, estado.detalle.ifBlank { null }, PasoEstado.Actual),
                )
            }
            val tono = when (report.estado) {
                "Pendiente" -> TonoEstado.Aviso
                "Validado", "Derivado" -> TonoEstado.Acento
                "Resuelto" -> TonoEstado.Exito
                "Rechazado" -> TonoEstado.Peligro
                "Fusionado" -> TonoEstado.Info
                else -> TonoEstado.Neutro
            }
            return Seguimiento(estado.titulo, estado.detalle, tono, pasos)
        }
    }
}
