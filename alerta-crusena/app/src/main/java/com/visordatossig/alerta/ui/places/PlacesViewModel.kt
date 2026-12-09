package com.visordatossig.alerta.ui.places

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.places.PlacesMessages
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.route.LatLon
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

/** Alta de un lugar. [point] solo existe después del GPS o de que la persona mueva el mapa (nunca el centro inicial). */
data class PlaceDraft(
    val nombre: String = "",
    val point: LatLon? = null,
    val recibirAvisos: Boolean = true,
    val locating: Boolean = false,
    val saving: Boolean = false,
    val error: String? = null,
)

data class PlacesUi(
    val loading: Boolean = true,
    val items: List<LugarGuardado> = emptyList(),
    val maximo: Int? = null,
    val error: String? = null,
    val message: String? = null,
    /** Lugares con un cambio en curso (avisos o borrado). */
    val busy: Set<String> = emptySet(),
    val draft: PlaceDraft? = null,
) {
    val summary: String?
        get() = when {
            loading || error != null -> null
            maximo != null -> "Guardaste ${items.size} de $maximo lugares."
            else -> "Guardaste ${items.size} lugares."
        }
}

/** «Mis lugares» (PT-24): todo por `/api/lugares`; el límite por cuenta y sus mensajes son del servidor. */
@HiltViewModel
class PlacesViewModel @Inject constructor(
    private val places: PlacesRepository,
    private val location: LocationProvider,
) : ViewModel() {

    private val _ui = MutableStateFlow(PlacesUi())
    val ui: StateFlow<PlacesUi> = _ui.asStateFlow()

    init {
        refresh()
    }

    fun refresh() {
        _ui.update { it.copy(loading = true, error = null) }
        viewModelScope.launch {
            when (val r = places.list()) {
                is ApiResult.Ok -> _ui.update { it.copy(loading = false, items = r.data.items, maximo = r.data.maximo) }
                is ApiResult.Problem -> _ui.update { it.copy(loading = false, error = r.message) }
                is ApiResult.Network -> _ui.update { it.copy(loading = false, error = r.message) }
            }
        }
    }

    fun dismissMessage() = _ui.update { it.copy(message = null) }

    fun startAdd() = _ui.update { it.copy(draft = PlaceDraft(), message = null) }

    fun cancelAdd() = _ui.update { it.copy(draft = null) }

    fun setName(nombre: String) = updateDraft { it.copy(nombre = nombre.take(PlacesMessages.MAX_NOMBRE), error = null) }

    fun setDraftNotices(enabled: Boolean) = updateDraft { it.copy(recibirAvisos = enabled) }

    /** La persona movió el mapa: el punto es el que queda bajo el pin. */
    fun setPointFromMap(point: LatLon) = updateDraft { it.copy(point = point, error = null) }

    fun locationPermissionDenied() = updateDraft { it.copy(error = PlacesMessages.NECESITA_PERMISO) }

    fun useCurrentLocation() {
        if (_ui.value.draft == null) return
        updateDraft { it.copy(locating = true, error = null) }
        viewModelScope.launch {
            val here = location.current()
            updateDraft {
                if (here == null) it.copy(locating = false, error = PlacesMessages.SIN_GPS)
                else it.copy(locating = false, point = here, error = null)
            }
        }
    }

    fun save() {
        val draft = _ui.value.draft ?: return
        if (draft.saving) return
        if (draft.point == null) {
            updateDraft { it.copy(error = PlacesMessages.SIN_UBICACION) }
            return
        }
        updateDraft { it.copy(saving = true, error = null) }
        viewModelScope.launch {
            when (val r = places.add(draft.nombre, draft.point, draft.recibirAvisos)) {
                is ApiResult.Ok -> _ui.update { it.copy(items = it.items + r.data, draft = null, message = "Guardaste «${r.data.nombre}».") }
                is ApiResult.Problem -> updateDraft { it.copy(saving = false, error = r.message) }
                is ApiResult.Network -> updateDraft { it.copy(saving = false, error = r.message) }
            }
        }
    }

    fun setNotices(lugar: LugarGuardado, enabled: Boolean) = withBusy(lugar) {
        when (val r = places.setRecibirAvisos(lugar, enabled)) {
            is ApiResult.Ok -> _ui.update { ui -> ui.copy(items = ui.items.map { if (it.id == lugar.id) r.data else it }) }
            is ApiResult.Problem -> _ui.update { it.copy(message = r.message) }
            is ApiResult.Network -> _ui.update { it.copy(message = r.message) }
        }
    }

    fun rename(lugar: LugarGuardado, nombre: String) = withBusy(lugar) {
        when (val r = places.rename(lugar, nombre)) {
            is ApiResult.Ok -> _ui.update { ui ->
                ui.copy(
                    items = ui.items.map { if (it.id == lugar.id) r.data else it },
                    message = if (r.data.nombre != lugar.nombre) "Cambiaste el nombre a «${r.data.nombre}»." else null,
                )
            }
            is ApiResult.Problem -> _ui.update { it.copy(message = r.message) }
            is ApiResult.Network -> _ui.update { it.copy(message = r.message) }
        }
    }

    fun delete(lugar: LugarGuardado) = withBusy(lugar) {
        when (val r = places.delete(lugar.id)) {
            is ApiResult.Ok -> _ui.update { ui -> ui.copy(items = ui.items.filterNot { it.id == lugar.id }, message = "Borraste «${lugar.nombre}».") }
            // 404: ya no existe en el servidor; se quita de la lista con el mensaje de la API.
            is ApiResult.Problem -> _ui.update { ui ->
                ui.copy(items = if (r.status == 404) ui.items.filterNot { it.id == lugar.id } else ui.items, message = r.message)
            }
            is ApiResult.Network -> _ui.update { it.copy(message = r.message) }
        }
    }

    private fun withBusy(lugar: LugarGuardado, block: suspend () -> Unit) {
        if (lugar.id in _ui.value.busy) return
        _ui.update { it.copy(busy = it.busy + lugar.id, message = null) }
        viewModelScope.launch {
            try {
                block()
            } finally {
                _ui.update { it.copy(busy = it.busy - lugar.id) }
            }
        }
    }

    private fun updateDraft(change: (PlaceDraft) -> PlaceDraft) = _ui.update { ui -> ui.draft?.let { ui.copy(draft = change(it)) } ?: ui }
}
