package com.visordatossig.alerta.offline

import android.content.Context
import androidx.hilt.work.HiltWorker
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.visordatossig.alerta.session.SessionStore
import dagger.assisted.Assisted
import dagger.assisted.AssistedInject
import java.util.concurrent.TimeUnit

/** Actualiza la copia sin conexión con red; los errores transitorios (sin red, 5xx, suma distinta) se reintentan. */
@HiltWorker
class OfflineCopyWorker @AssistedInject constructor(
    @Assisted context: Context,
    @Assisted params: WorkerParameters,
    private val sync: OfflineCopySync,
    private val session: SessionStore,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = when (val result = sync.sync(session.current()?.cuenta?.roles.orEmpty())) {
        is OfflineSyncResult.Failed -> if (result.retry && runAttemptCount < MAX_ATTEMPTS) Result.retry() else Result.failure()
        else -> Result.success()
    }

    companion object {
        const val PERIODIC_NAME = "alerta-copia-sin-conexion"
        const val NOW_NAME = "alerta-copia-sin-conexion-ahora"
        /** Cada cuánto se actualiza con red (las restricciones cambian con cada incidente validado). */
        const val PERIODIC_MINUTES = 30L
        private const val MAX_ATTEMPTS = 5
    }
}

class WorkManagerOfflineCopyScheduler(private val context: Context) : OfflineCopyScheduler {
    private val connected get() = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()

    override fun schedule() {
        val periodic = PeriodicWorkRequestBuilder<OfflineCopyWorker>(OfflineCopyWorker.PERIODIC_MINUTES, TimeUnit.MINUTES)
            .setConstraints(connected)
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 1, TimeUnit.MINUTES)
            .build()
        // KEEP: volver a abrir la app no reinicia el período.
        WorkManager.getInstance(context)
            .enqueueUniquePeriodicWork(OfflineCopyWorker.PERIODIC_NAME, ExistingPeriodicWorkPolicy.KEEP, periodic)
        refreshNow()
    }

    override fun refreshNow() {
        val request = OneTimeWorkRequestBuilder<OfflineCopyWorker>()
            .setConstraints(connected)
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(OfflineCopyWorker.NOW_NAME, ExistingWorkPolicy.REPLACE, request)
    }

    override fun cancel() {
        WorkManager.getInstance(context).apply {
            cancelUniqueWork(OfflineCopyWorker.PERIODIC_NAME)
            cancelUniqueWork(OfflineCopyWorker.NOW_NAME)
        }
    }
}
