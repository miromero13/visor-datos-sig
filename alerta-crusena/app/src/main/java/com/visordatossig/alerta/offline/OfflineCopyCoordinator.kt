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
 * Sigue la sesión: toda cuenta con sesión (S32, ciudadanía incluida) programa la descarga para calcular rutas seguras sin
 * conexión; al cerrar la sesión se cancela y se borra la copia.
 */
class OfflineCopyCoordinator(
    private val session: SessionStore,
    private val scheduler: OfflineCopyScheduler,
    private val sync: OfflineCopySync,
) {
    fun start(scope: CoroutineScope): Job = scope.launch {
        session.session
            .map { s -> s != null }
            .distinctUntilChanged()
            .collect { signedIn ->
                if (signedIn) {
                    scheduler.schedule()
                } else {
                    scheduler.cancel()
                    sync.clear()
                }
            }
    }
}
