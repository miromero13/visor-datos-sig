package com.visordatossig.alerta.cuadrilla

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

/**
 * Envía la cola de ejecuciones de cuadrilla cuando vuelve la red (misma estrategia `PendingSyncWorker` /
 * `ReportUploadWorker` con espera exponencial y una clave de idempotencia por ejecución).
 */
@HiltWorker
class ExecutionUploadWorker @AssistedInject constructor(
    @Assisted context: Context,
    @Assisted params: WorkerParameters,
    private val sender: ExecutionSender,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = if (sender.flush()) Result.success() else Result.retry()

    companion object {
        const val UNIQUE_NAME = "alerta-envio-ejecuciones"
    }
}

class WorkManagerExecutionScheduler(private val context: Context) : ExecutionScheduler {
    override fun schedule() {
        val request = OneTimeWorkRequestBuilder<ExecutionUploadWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(ExecutionUploadWorker.UNIQUE_NAME, ExistingWorkPolicy.APPEND_OR_REPLACE, request)
    }
}
