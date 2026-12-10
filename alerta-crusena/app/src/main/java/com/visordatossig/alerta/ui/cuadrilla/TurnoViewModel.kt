package com.visordatossig.alerta.ui.cuadrilla

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.turno.TurnoController
import com.visordatossig.alerta.turno.TurnoEstado
import com.visordatossig.alerta.turno.TurnoMensajes
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

/** Estado de la tarjeta del turno: el del controlador, la explicación previa abierta y un aviso propio de la pantalla. */
data class TurnoUi(
    val estado: TurnoEstado = TurnoEstado(),
    val explicacion: Boolean = false,
    val aviso: String? = null,
) {
    /** Aviso a mostrar: el de la pantalla (permiso denegado) o el del controlador (fin, 401, 403, rol). */
    val mensaje: String? get() = aviso ?: estado.mensaje
}

/**
 * «Iniciar turno» / «Terminar turno» del modo Cuadrilla (S29, D1), igual en «Turno en una pantalla» y «Manos libres».
 * Antes de iniciar se muestra qué se comparte, con quién y cuándo; recién con «Entendido» se piden los permisos
 * (ubicación precisa y, en Android 13+, notificaciones). Nunca se pide ubicación en segundo plano: el servicio en primer
 * plano se inicia con la pantalla a la vista.
 */
@HiltViewModel
class TurnoViewModel @Inject constructor(private val turno: TurnoController) : ViewModel() {

    private val explicacion = MutableStateFlow(false)
    private val aviso = MutableStateFlow<String?>(null)

    val ui: StateFlow<TurnoUi> = combine(turno.estado, explicacion, aviso) { estado, abierta, propio ->
        TurnoUi(estado, abierta, propio)
    }.stateIn(viewModelScope, SharingStarted.Eagerly, TurnoUi(turno.estado.value))

    fun pedirInicio() {
        aviso.value = null
        turno.limpiarMensaje()
        explicacion.value = true
    }

    fun cancelarExplicacion() {
        explicacion.value = false
    }

    /** Resultado del pedido de permisos; sin ubicación precisa el turno no empieza. */
    fun permisosResueltos(ubicacionPrecisa: Boolean) {
        explicacion.value = false
        if (!ubicacionPrecisa) {
            aviso.value = TurnoMensajes.SIN_PERMISO
            return
        }
        aviso.value = null
        turno.iniciar()
    }

    fun terminar() {
        viewModelScope.launch { turno.terminar() }
    }

    fun cerrarMensaje() {
        aviso.value = null
        turno.limpiarMensaje()
    }
}
