package com.visordatossig.alerta.push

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

/** Registra el token en la API con red; los errores transitorios (sin red, 429, 5xx) se reintentan. */
@HiltWorker
class PushRegistrationWorker @AssistedInject constructor(
    @Assisted context: Context,
    @Assisted params: WorkerParameters,
    private val registrar: PushRegistrar,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = when (val result = registrar.register()) {
        is PushResult.Failed -> if (result.retry && runAttemptCount < MAX_ATTEMPTS) Result.retry() else Result.failure()
        else -> Result.success()
    }

    companion object {
        const val UNIQUE_NAME = "alerta-registro-push"
        private const val MAX_ATTEMPTS = 8
    }
}

class WorkManagerPushScheduler(private val context: Context) : PushScheduler {
    override fun schedule() {
        val request = OneTimeWorkRequestBuilder<PushRegistrationWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        // REPLACE: un token nuevo reemplaza al registro que estaba esperando.
        WorkManager.getInstance(context).enqueueUniqueWork(PushRegistrationWorker.UNIQUE_NAME, ExistingWorkPolicy.REPLACE, request)
    }

    override fun cancel() {
        WorkManager.getInstance(context).cancelUniqueWork(PushRegistrationWorker.UNIQUE_NAME)
    }
}
