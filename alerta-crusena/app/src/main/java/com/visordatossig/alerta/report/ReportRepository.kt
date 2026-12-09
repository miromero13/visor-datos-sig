package com.visordatossig.alerta.report

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.ReportePropio
import com.visordatossig.alerta.network.apiCall
import kotlinx.coroutines.flow.Flow
import java.io.File
import java.time.Clock
import java.util.UUID

/** Lo que completó la persona en el formulario. [fotoPath]: foto ya achicada en el almacenamiento privado. */
data class ReportDraft(
    val idTipo: Int,
    val tipoNombre: String,
    val lat: Double,
    val lon: Double,
    val descripcion: String?,
    val fotoPath: String?,
)

sealed interface SubmitOutcome {
    data class Sent(val codigoSeguimiento: String) : SubmitOutcome
    /** Quedó guardado en el teléfono y se envía solo al volver la señal. */
    data class Queued(val reason: String) : SubmitOutcome
    /** La API lo rechazó: el formulario conserva todo para corregir y reintentar. */
    data class Rejected(val message: String) : SubmitOutcome
}

/** Programa el envío en segundo plano (WorkManager con red disponible). */
fun interface ReportScheduler {
    fun schedule()
}

object ReportMessages {
    const val QUEUED = "Guardado en este teléfono. Se enviará solo una vez al volver la señal; el código aparecerá entonces en «Mis reportes»."
    const val MAX_DESCRIPTION = 500
    const val DESCRIPTION_TOO_LONG = "La descripción puede tener hasta 500 caracteres."
}

/**
 * Reporte ciudadano (PT-23): primero se guarda en Room (nunca se pierde), después se intenta enviar; si no se puede,
 * WorkManager lo reintenta con red. «Mis reportes» combina la cola local con `GET /api/incidentes/mios`.
 */
class ReportRepository(
    private val dao: PendingReportDao,
    private val sender: ReportSender,
    private val api: IncidentesApi,
    private val scheduler: ReportScheduler,
    private val clock: Clock = Clock.systemUTC(),
    private val newKey: () -> String = { UUID.randomUUID().toString() },
) {
    val unsent: Flow<List<PendingReport>> get() = dao.observeUnsent()

    suspend fun submit(draft: ReportDraft): SubmitOutcome {
        val descripcion = draft.descripcion?.trim()?.takeIf { it.isNotEmpty() }
        if (descripcion != null && descripcion.length > ReportMessages.MAX_DESCRIPTION) return SubmitOutcome.Rejected(ReportMessages.DESCRIPTION_TOO_LONG)
        val key = newKey()
        dao.insert(
            PendingReport(
                idempotencyKey = key,
                idTipo = draft.idTipo,
                tipoNombre = draft.tipoNombre,
                lat = draft.lat,
                lon = draft.lon,
                descripcion = descripcion,
                fotoPath = draft.fotoPath,
                creadoEn = clock.millis(),
            )
        )
        return when (val outcome = sender.send(key)) {
            is SendOutcome.Sent -> SubmitOutcome.Sent(outcome.codigoSeguimiento)
            is SendOutcome.Rejected -> {
                // El formulario conserva los datos (y la foto): la fila inválida no queda en la cola.
                dao.deleteUnsent(key)
                SubmitOutcome.Rejected(outcome.message)
            }
            is SendOutcome.Retry -> {
                scheduler.schedule()
                SubmitOutcome.Queued(outcome.message)
            }
            SendOutcome.NotPending -> SubmitOutcome.Queued(ReportMessages.QUEUED)
        }
    }

    /** Al abrir la app: si quedó algo sin enviar (por ejemplo, la app se cerró antes de programarlo), se programa. */
    suspend fun scheduleIfPending() {
        if (dao.pending().isNotEmpty()) scheduler.schedule()
    }

    /** «Reintentar ahora»: envía lo pendiente y, si algo queda, lo deja programado. */
    suspend fun retryNow(): Boolean {
        val done = sender.flush()
        if (!done) scheduler.schedule()
        return done
    }

    /** Descarta un reporte que todavía no se envió (pendiente o rechazado) y su foto. */
    suspend fun discard(report: PendingReport) {
        if (dao.deleteUnsent(report.idempotencyKey) > 0) report.fotoPath?.let { File(it).delete() }
    }

    suspend fun mine(): ApiResult<List<ReportePropio>> = when (val r = apiCall { api.mios() }) {
        is ApiResult.Ok -> ApiResult.Ok(r.data.items)
        is ApiResult.Problem -> r
        is ApiResult.Network -> r
    }
}
