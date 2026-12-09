package com.visordatossig.alerta.cuadrilla

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.EjecucionCuadrilla
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.network.apiCall
import kotlinx.coroutines.flow.Flow
import java.io.File
import java.time.Clock
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.util.UUID

/** Datos que la cuadrilla completó para ejecutar una orden. [fotoPath]: JPEG ya achicado y sin EXIF. */
data class ExecutionDraft(
    val idOrden: String,
    val ordenResumen: String,
    val resultado: ExecutionResult,
    val observacion: String?,
    val lat: Double?,
    val lon: Double?,
    val fotoPath: String?,
)

sealed interface ExecutionSubmitOutcome {
    data class Sent(val ejecucion: EjecucionCuadrilla, val orden: OrdenCuadrilla) : ExecutionSubmitOutcome
    /** Guardado en el teléfono; se enviará una sola vez al volver la señal con la misma clave de idempotencia. */
    data class Queued(val idempotencyKey: String, val reason: String) : ExecutionSubmitOutcome
    /** La API rechazó la ejecución (400, 403, 404, 409, 422). */
    data class Rejected(val status: Int, val message: String) : ExecutionSubmitOutcome
}

fun interface ExecutionScheduler {
    fun schedule()
}

object CuadrillaMessages {
    const val MAX_OBSERVACION = 500
    const val OBSERVACION_LARGA = "La observación puede tener hasta 500 caracteres."
    const val GPS_INCOMPLETO = "Indicá la ubicación GPS con lat y lon (las dos o ninguna)."
    const val QUEUED = "Guardado en este teléfono. Se enviará una sola vez al volver la señal."
    const val FOREIGN_ORDER = "Esta orden no pertenece a tu cuadrilla o ya no existe."
}

/**
 * Órdenes propias y ejecuciones de cuadrilla (Etapa 7, PT-27). Primero guarda cada ejecución en Room con su clave de
 * idempotencia y hora del dispositivo; si no hay red, WorkManager la reintenta con los mismos datos hasta confirmar.
 */
class CuadrillaRepository(
    private val dao: PendingExecutionDao,
    private val sender: ExecutionSender,
    private val api: CuadrillasApi,
    private val scheduler: ExecutionScheduler,
    private val clock: Clock = Clock.systemDefaultZone(),
    private val newKey: () -> String = { UUID.randomUUID().toString() },
) {
    val unsent: Flow<List<PendingExecution>> get() = dao.observeUnsent()

    fun unsentForOrder(idOrden: String): Flow<List<PendingExecution>> = dao.observeForOrder(idOrden)

    suspend fun myOrders(estado: String? = null): ApiResult<List<OrdenCuadrilla>> = when (val r = apiCall { api.misOrdenes(estado) }) {
        is ApiResult.Ok -> ApiResult.Ok(r.data.items)
        is ApiResult.Problem -> r
        is ApiResult.Network -> r
    }

    suspend fun orderDetail(id: String): ApiResult<OrdenCuadrilla> = apiCall { api.orden(id) }

    suspend fun submitExecution(draft: ExecutionDraft): ExecutionSubmitOutcome {
        val observacion = draft.observacion?.trim()?.takeIf { it.isNotEmpty() }
        if (observacion != null && observacion.length > CuadrillaMessages.MAX_OBSERVACION) {
            return ExecutionSubmitOutcome.Rejected(400, CuadrillaMessages.OBSERVACION_LARGA)
        }
        if ((draft.lat == null) != (draft.lon == null)) {
            return ExecutionSubmitOutcome.Rejected(400, CuadrillaMessages.GPS_INCOMPLETO)
        }
        val key = newKey()
        val fechaDispositivo = OffsetDateTime.now(clock).format(DateTimeFormatter.ISO_OFFSET_DATE_TIME)
        dao.insert(
            PendingExecution(
                idempotencyKey = key,
                idOrden = draft.idOrden,
                ordenResumen = draft.ordenResumen,
                resultado = draft.resultado.apiValue,
                observacion = observacion,
                lat = draft.lat,
                lon = draft.lon,
                fechaDispositivo = fechaDispositivo,
                fotoPath = draft.fotoPath,
                creadoEn = clock.millis(),
            )
        )
        return when (val outcome = sender.send(key)) {
            is ExecutionSendOutcome.Sent -> ExecutionSubmitOutcome.Sent(outcome.ejecucion, outcome.orden)
            is ExecutionSendOutcome.Rejected -> {
                dao.deleteUnsent(key)
                ExecutionSubmitOutcome.Rejected(outcome.status, outcome.message)
            }
            is ExecutionSendOutcome.Retry -> {
                scheduler.schedule()
                ExecutionSubmitOutcome.Queued(key, outcome.message)
            }
            ExecutionSendOutcome.NotPending -> ExecutionSubmitOutcome.Queued(key, CuadrillaMessages.QUEUED)
        }
    }

    suspend fun scheduleIfPending() {
        if (dao.pending().isNotEmpty()) scheduler.schedule()
    }

    suspend fun retryNow(): Boolean {
        val done = sender.flush()
        if (!done) scheduler.schedule()
        return done
    }

    suspend fun discard(execution: PendingExecution) {
        if (dao.deleteUnsent(execution.idempotencyKey) > 0) {
            execution.fotoPath?.let { File(it).delete() }
        }
    }
}
