package com.visordatossig.alerta.cuadrilla

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.EjecucionCuadrilla
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.network.defaultMessageFor
import com.visordatossig.alerta.network.problemDetail
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.report.ReportSender
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.SerializationException
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.asRequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.File
import java.io.IOException
import java.time.Clock
import java.time.Duration

sealed interface ExecutionSendOutcome {
    data class Sent(val ejecucion: EjecucionCuadrilla, val orden: OrdenCuadrilla) : ExecutionSendOutcome
    /** Sin red, límite (429), sesión por renovar o error del servidor: queda en la cola y se reintenta con la misma clave. */
    data class Retry(val message: String) : ExecutionSendOutcome
    /** La API rechazó la ejecución (400/403/404/409/422): no se reintenta sola. */
    data class Rejected(val status: Int, val message: String) : ExecutionSendOutcome
    /** La fila ya no está pendiente (otro envío la confirmó o se descartó). */
    data object NotPending : ExecutionSendOutcome
}

/**
 * Envía las ejecuciones de la cola con `POST /api/cuadrillas/ordenes/{id}/ejecutar` (multipart). Un envío a la vez
 * ([mutex]): el envío inmediato y el de WorkManager nunca mandan la misma fila a la vez. Tanto 201 (creada) como 200
 * (reintento idempotente) la marcan [QueueState.SENT] y borran la foto local.
 */
class ExecutionSender(
    private val dao: PendingExecutionDao,
    private val api: CuadrillasApi,
    private val clock: Clock = Clock.systemUTC(),
) {
    private val mutex = Mutex()

    suspend fun send(key: String): ExecutionSendOutcome = mutex.withLock {
        val execution = dao.get(key)?.takeIf { it.estado == QueueState.PENDING } ?: return@withLock ExecutionSendOutcome.NotPending
        sendLocked(execution)
    }

    /** Envía todas las pendientes, de la más vieja a la más nueva. True si no queda nada para reintentar. */
    suspend fun flush(): Boolean = mutex.withLock {
        dao.pruneSent(clock.millis() - SENT_RETENTION.toMillis())
        var done = true
        for (execution in dao.pending()) {
            when (val outcome = sendLocked(execution)) {
                is ExecutionSendOutcome.Retry -> {
                    done = false
                    if (outcome.message == ApiMessages.NETWORK) break
                }
                else -> Unit
            }
        }
        done
    }

    private suspend fun sendLocked(execution: PendingExecution): ExecutionSendOutcome {
        val photo = execution.fotoPath?.let(::File)?.takeIf { it.isFile }
        val hasGps = execution.lat != null && execution.lon != null && execution.lat.isFinite() && execution.lon.isFinite()
        val response = try {
            api.ejecutar(
                id = execution.idOrden,
                idempotencyKey = execution.idempotencyKey,
                resultado = execution.resultado.toRequestBody(TEXT),
                observacion = execution.observacion?.takeIf { it.isNotBlank() }?.toRequestBody(TEXT),
                lat = if (hasGps) ReportSender.coordinate(execution.lat!!).toRequestBody(TEXT) else null,
                lon = if (hasGps) ReportSender.coordinate(execution.lon!!).toRequestBody(TEXT) else null,
                fechaDispositivo = execution.fechaDispositivo.toRequestBody(TEXT),
                foto = photo?.let { MultipartBody.Part.createFormData("foto", "ejecucion.jpg", it.asRequestBody(JPEG)) },
            )
        } catch (_: IOException) {
            return retry(execution, ApiMessages.NETWORK)
        } catch (_: SerializationException) {
            // Respuesta ilegible: no sabemos si quedó guardada; se reintenta con la misma clave.
            return retry(execution, ApiMessages.SERVER)
        }
        val body = response.body()
        if (response.isSuccessful && body != null) {
            dao.markSent(execution.idempotencyKey, body.data.ejecucion.id, clock.millis())
            photo?.delete()
            return ExecutionSendOutcome.Sent(body.data.ejecucion, body.data.orden)
        }
        val code = response.code()
        val message = response.problemDetail(ApiJson) ?: defaultMessageFor(code)
        return if (code in PERMANENT) {
            dao.markRejected(execution.idempotencyKey, message)
            ExecutionSendOutcome.Rejected(code, message)
        } else {
            retry(execution, message)
        }
    }

    private suspend fun retry(execution: PendingExecution, message: String): ExecutionSendOutcome {
        dao.markRetry(execution.idempotencyKey, message)
        return ExecutionSendOutcome.Retry(message)
    }

    companion object {
        private val TEXT = "text/plain; charset=utf-8".toMediaType()
        private val JPEG = "image/jpeg".toMediaType()

        /** 400 (dato), 403/404 (orden ajena o inexistente), 409 (orden cerrada), 422 (clave usada con otra ejecución). */
        val PERMANENT = setOf(400, 403, 404, 409, 413, 415, 422)
        val SENT_RETENTION: Duration = Duration.ofDays(7)
    }
}
