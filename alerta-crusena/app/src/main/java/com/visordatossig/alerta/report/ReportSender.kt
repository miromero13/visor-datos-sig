package com.visordatossig.alerta.report

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.defaultMessageFor
import com.visordatossig.alerta.network.problemDetail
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
import java.util.Locale

sealed interface SendOutcome {
    data class Sent(val codigoSeguimiento: String) : SendOutcome
    /** Sin red, límite (429), sesión por renovar o error del servidor: queda en la cola y se reintenta. */
    data class Retry(val message: String) : SendOutcome
    /** La API rechazó el reporte (400/403): no se reintenta solo. */
    data class Rejected(val message: String) : SendOutcome
    /** La fila ya no está pendiente (otro envío la confirmó o se descartó). */
    data object NotPending : SendOutcome
}

/**
 * Envía los reportes de la cola con `POST /api/incidentes` (multipart). Un envío a la vez ([mutex]): el envío
 * inmediato del formulario y el de WorkManager nunca mandan la misma fila dos veces. Una fila confirmada (201) queda
 * como [QueueState.SENT] y ya no se envía; la misma [PendingReport.idempotencyKey] viaja en cada intento.
 */
class ReportSender(
    private val dao: PendingReportDao,
    private val api: IncidentesApi,
    private val clock: Clock = Clock.systemUTC(),
) {
    private val mutex = Mutex()

    /** Envía una fila; la usa el formulario justo después de guardarla. */
    suspend fun send(key: String): SendOutcome = mutex.withLock {
        val report = dao.get(key)?.takeIf { it.estado == QueueState.PENDING } ?: return@withLock SendOutcome.NotPending
        sendLocked(report)
    }

    /** Envía todas las pendientes, de la más vieja a la más nueva. True si no queda nada para reintentar. */
    suspend fun flush(): Boolean = mutex.withLock {
        dao.pruneSent(clock.millis() - SENT_RETENTION.toMillis())
        var done = true
        for (report in dao.pending()) {
            when (val outcome = sendLocked(report)) {
                is SendOutcome.Retry -> {
                    done = false
                    // Sin red no tiene sentido seguir probando con las demás ahora.
                    if (outcome.message == ApiMessages.NETWORK) break
                }
                else -> Unit
            }
        }
        done
    }

    private suspend fun sendLocked(report: PendingReport): SendOutcome {
        val photo = report.fotoPath?.let(::File)?.takeIf { it.isFile }
        val response = try {
            api.reportar(
                idempotencyKey = report.idempotencyKey,
                idTipo = report.idTipo.toString().toRequestBody(TEXT),
                lat = coordinate(report.lat).toRequestBody(TEXT),
                lon = coordinate(report.lon).toRequestBody(TEXT),
                descripcion = report.descripcion?.takeIf { it.isNotBlank() }?.toRequestBody(TEXT),
                foto = photo?.let { MultipartBody.Part.createFormData("foto", "reporte.jpg", it.asRequestBody(JPEG)) },
            )
        } catch (_: IOException) {
            return retry(report, ApiMessages.NETWORK)
        } catch (_: SerializationException) {
            // 201 ilegible: no sabemos si quedó guardado; se reintenta con la misma clave.
            return retry(report, ApiMessages.SERVER)
        }
        val body = response.body()
        if (response.isSuccessful && body != null) {
            dao.markSent(report.idempotencyKey, body.data.codigoSeguimiento, body.data.id, clock.millis())
            photo?.delete()
            return SendOutcome.Sent(body.data.codigoSeguimiento)
        }
        val code = response.code()
        val message = response.problemDetail(ApiJson) ?: defaultMessageFor(code)
        return if (code in PERMANENT) {
            dao.markRejected(report.idempotencyKey, message)
            SendOutcome.Rejected(message)
        } else {
            retry(report, message)
        }
    }

    private suspend fun retry(report: PendingReport, message: String): SendOutcome {
        dao.markRetry(report.idempotencyKey, message)
        return SendOutcome.Retry(message)
    }

    companion object {
        private val TEXT = "text/plain; charset=utf-8".toMediaType()
        private val JPEG = "image/jpeg".toMediaType()

        /** 400 (dato inválido) y 403 (cuenta sin permiso o suspendida) no cambian reintentando. 401 espera a renovar. */
        val PERMANENT = setOf(400, 403, 404, 413, 415, 422)
        val SENT_RETENTION: Duration = Duration.ofDays(7)

        /** Siempre con punto decimal, sin importar el idioma del teléfono. */
        fun coordinate(value: Double): String = String.format(Locale.ROOT, "%.7f", value)
    }
}
