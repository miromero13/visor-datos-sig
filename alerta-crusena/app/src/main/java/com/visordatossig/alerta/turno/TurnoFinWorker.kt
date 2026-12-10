package com.visordatossig.alerta.turno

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

/** Manda el `turno: "fin"` que no salió por falta de red (con red y espera exponencial; vence a las 12 h). */
@HiltWorker
class TurnoFinWorker @AssistedInject constructor(
    @Assisted context: Context,
    @Assisted params: WorkerParameters,
    private val turno: TurnoController,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result = if (turno.enviarFinPendiente()) Result.success() else Result.retry()

    companion object {
        const val UNIQUE_NAME = "alerta-turno-fin"
    }
}

class WorkManagerFinScheduler(private val context: Context) : FinScheduler {
    override fun programar() {
        val request = OneTimeWorkRequestBuilder<TurnoFinWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(TurnoFinWorker.UNIQUE_NAME, ExistingWorkPolicy.REPLACE, request)
    }
}
