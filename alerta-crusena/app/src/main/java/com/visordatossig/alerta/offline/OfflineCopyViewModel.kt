package com.visordatossig.alerta.offline

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.session.SessionStore
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import javax.inject.Inject

/** «Copia sin conexión» (toda cuenta con sesión, S32): estado de la copia y «Actualizar ahora». */
@HiltViewModel
class OfflineCopyViewModel @Inject constructor(
    private val sync: OfflineCopySync,
    private val session: SessionStore,
    private val scheduler: OfflineCopyScheduler,
) : ViewModel() {

    val state: StateFlow<OfflineCopyState> get() = sync.state

    /** Descarga ya; si no hay señal (o falla algo pasajero) queda programada para cuando vuelva la conexión. */
    fun refreshNow(): Job = viewModelScope.launch {
        val result = sync.sync(signedIn = session.current() != null)
        if (result is OfflineSyncResult.Failed && result.retry) scheduler.refreshNow()
    }
}
