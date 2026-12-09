package com.visordatossig.alerta.offline

import com.visordatossig.alerta.session.SessionStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** Descarga en segundo plano (WorkManager, con red). */
interface OfflineCopyScheduler {
    /** Periódica, más una inmediata. */
    fun schedule()
    /** Una descarga en cuanto haya red («Actualizar ahora» sin señal). */
    fun refreshNow()
    fun cancel()
}

/**
 * Sigue la sesión: una cuenta del equipo programa la descarga; sin sesión o sin rol del equipo se cancela y se borra la
 * copia (las restricciones son datos del equipo). La ciudadanía nunca descarga.
 */
class OfflineCopyCoordinator(
    private val session: SessionStore,
    private val scheduler: OfflineCopyScheduler,
    private val sync: OfflineCopySync,
) {
    fun start(scope: CoroutineScope): Job = scope.launch {
        session.session
            .map { s -> s?.cuenta?.roles?.let(::hasTeamRole) == true }
            .distinctUntilChanged()
            .collect { team ->
                if (team) {
                    scheduler.schedule()
                } else {
                    scheduler.cancel()
                    sync.clear()
                }
            }
    }
}
