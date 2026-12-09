package com.visordatossig.alerta.push

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class PushSettingsUi(val working: Boolean = false, val message: String? = null)

/** «Avisos en este teléfono»: estado del registro y, para el rol Validador, el aviso de reportes pendientes (PT-47). */
@HiltViewModel
class PushSettingsViewModel @Inject constructor(private val registrar: PushRegistrar) : ViewModel() {

    private val _ui = MutableStateFlow(PushSettingsUi())
    val ui: StateFlow<PushSettingsUi> = _ui.asStateFlow()

    val configured: Boolean get() = registrar.configured
    val device: StateFlow<PushDeviceStore.Device?> get() = registrar.device

    /** Registra otra vez el teléfono (por ejemplo, después de activar las notificaciones). */
    fun retry() = run(null)

    fun setAvisosPendientes(enabled: Boolean) = run(enabled)

    private fun run(avisosPendientes: Boolean?) {
        if (!configured) {
            _ui.value = PushSettingsUi(message = PushMessages.NOT_CONFIGURED)
            return
        }
        _ui.update { it.copy(working = true, message = null) }
        viewModelScope.launch {
            val message = when (val result = registrar.register(avisosPendientes)) {
                is PushResult.Registered -> when (avisosPendientes) {
                    null -> null
                    else -> if (result.device.avisosPendientes) PushMessages.PENDIENTES_ON else PushMessages.PENDIENTES_OFF
                }
                is PushResult.Failed -> result.message
                PushResult.NotConfigured -> PushMessages.NOT_CONFIGURED
                PushResult.NoSession -> null
            }
            _ui.value = PushSettingsUi(working = false, message = message)
        }
    }
}
