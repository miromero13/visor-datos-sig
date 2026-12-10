package com.visordatossig.alerta.ui.cuadrilla

import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.report.QueueState
import java.time.OffsetDateTime
import java.time.format.DateTimeParseException

/**
 * «Mantener para cerrar» (02): mantener pulsado [DURACION_MS] confirma; soltar antes no hace nada. Estado inmutable
 * para que la pantalla lo guarde y lo actualice cuadro a cuadro. Una vez confirmado no vuelve a arrancar.
 */
data class MantenerParaCerrar(val desdeMs: Long? = null, val confirmado: Boolean = false) {
    val manteniendo: Boolean get() = desdeMs != null

    fun presionar(ahoraMs: Long, habilitado: Boolean): MantenerParaCerrar =
        if (!habilitado || confirmado) this else MantenerParaCerrar(desdeMs = ahoraMs)

    fun avance(ahoraMs: Long): Float = when {
        confirmado -> 1f
        desdeMs == null -> 0f
        else -> ((ahoraMs - desdeMs).toFloat() / DURACION_MS).coerceIn(0f, 1f)
    }

    fun actualizar(ahoraMs: Long): MantenerParaCerrar =
        if (desdeMs != null && ahoraMs - desdeMs >= DURACION_MS) MantenerParaCerrar(confirmado = true) else this

    fun soltar(ahoraMs: Long): MantenerParaCerrar {
        if (confirmado) return this
        val next = actualizar(ahoraMs)
        return if (next.confirmado) next else MantenerParaCerrar()
    }

    companion object {
        const val DURACION_MS = 1_200L
    }
}

/** Lo que falta antes de poder cerrar la orden. */
enum class Faltante(val texto: String) {
    Resultado("elegir el resultado"),
    FotoEnPreparacion("esperar que se prepare la foto"),
}

/**
 * Validación del cierre. La API (`POST /api/cuadrillas/ordenes/{id}/ejecutar`) exige solo el resultado; la observación
 * es opcional para los tres resultados (hasta 500 caracteres, que el formulario ya corta).
 */
object ReglasEjecucion {
    fun faltantes(form: ExecutionFormUi): List<Faltante> = buildList {
        if (form.resultado == null) add(Faltante.Resultado)
        if (form.processingPhoto) add(Faltante.FotoEnPreparacion)
    }

    fun textoFaltantes(faltantes: List<Faltante>): String? = when (faltantes.size) {
        0 -> null
        1 -> "Falta: ${faltantes[0].texto}."
        else -> "Falta: " + faltantes.dropLast(1).joinToString(", ") { it.texto } + " y ${faltantes.last().texto}."
    }
}

/** Estado de una ejecución guardada en el teléfono (pila de envíos del 02, estado de un vistazo del 03). */
enum class EstadoEnvio(val etiqueta: String) {
    Guardado("Guardado en el teléfono"),
    Enviando("Enviando"),
    Confirmado("Confirmado por el servidor"),
    Error("No se pudo enviar"),
    ;

    companion object {
        fun de(ejecucion: PendingExecution, reintentando: Boolean): EstadoEnvio = when (ejecucion.estado) {
            QueueState.SENT -> Confirmado
            QueueState.REJECTED -> Error
            else -> if (reintentando) Enviando else Guardado
        }
    }
}

/** Estado del turno para leer de un vistazo (03, pantalla 5); null = nada que avisar, se muestra la orden. */
enum class Vistazo {
    Reasignada,
    Cargando,
    Error,
    EnvioConError,
    EnvioPendiente,
    SinOrdenes,
    ;

    companion object {
        fun de(ui: CuadrillaUi): Vistazo? = when {
            ui.ordenQuitada && ui.message != null -> Reasignada
            ui.loading && ui.orders.isEmpty() -> Cargando
            ui.error != null -> Error
            ui.unsent.any { it.estado == QueueState.REJECTED } -> EnvioConError
            ui.unsent.any { it.estado == QueueState.PENDING } -> EnvioPendiente
            ui.orders.isEmpty() -> SinOrdenes
            else -> null
        }
    }
}

private fun rangoPrioridad(prioridad: String): Int = when (prioridad.lowercase()) {
    "alta" -> 0
    "media" -> 1
    "baja" -> 2
    else -> 3
}

private fun instante(iso: String?): Long? = try {
    iso?.let { OffsetDateTime.parse(it).toInstant().toEpochMilli() }
} catch (_: DateTimeParseException) {
    null
}

/** Orden del día: prioridad Alta, Media, Baja (otras al final); después la asignada antes (sin fecha al final); por último el id. */
fun ordenarOrdenes(ordenes: List<OrdenCuadrilla>): List<OrdenCuadrilla> = ordenes.sortedWith(
    compareBy<OrdenCuadrilla> { rangoPrioridad(it.prioridad) }
        .thenBy(nullsLast()) { instante(it.fechaAsignacion) }
        .thenBy { it.id }
)
