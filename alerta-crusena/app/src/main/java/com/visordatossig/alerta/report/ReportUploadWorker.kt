package com.visordatossig.alerta.report

import android.content.Context
import androidx.hilt.work.HiltWorker
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import dagger.assisted.Assisted
import dagger.assisted.AssistedInject
import java.util.concurrent.TimeUnit

/** Envía la cola de reportes cuando hay red; si algo queda pendiente, WorkManager reintenta con espera exponencial. */
@HiltWorker
class ReportUploadWorker @AssistedInject constructor(
    @Assisted context: Context,
    @Assisted params: WorkerParameters,
    private val sender: ReportSender,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = if (sender.flush()) Result.success() else Result.retry()

    companion object {
        const val UNIQUE_NAME = "alerta-envio-reportes"
    }
}

class WorkManagerReportScheduler(private val context: Context) : ReportScheduler {
    override fun schedule() {
        val request = OneTimeWorkRequestBuilder<ReportUploadWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        // APPEND_OR_REPLACE: un reporte guardado mientras corre un envío igual tiene su propia pasada.
        WorkManager.getInstance(context).enqueueUniqueWork(ReportUploadWorker.UNIQUE_NAME, ExistingWorkPolicy.APPEND_OR_REPLACE, request)
    }
}
