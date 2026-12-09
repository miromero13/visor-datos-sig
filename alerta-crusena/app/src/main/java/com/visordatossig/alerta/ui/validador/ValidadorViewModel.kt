package com.visordatossig.alerta.ui.validador

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.DetalleIncidenteData
import com.visordatossig.alerta.network.EntidadResponsable
import com.visordatossig.alerta.network.IncidenteEquipo
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.report.CatalogRepository
import com.visordatossig.alerta.validador.Bandeja
import com.visordatossig.alerta.validador.ValidadorMessages
import com.visordatossig.alerta.validador.ValidadorRepository
import com.visordatossig.alerta.validador.buildValidarRequest
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class InboxUi(
    val bandeja: Bandeja = Bandeja.Pendientes,
    val loading: Boolean = true,
    val items: List<IncidenteEquipo> = emptyList(),
    val total: Int = 0,
    val sinRemapear: Int? = null,
    val error: String? = null,
)

data class DetailUi(
    val id: String,
    val loading: Boolean = true,
    val data: DetalleIncidenteData? = null,
    val photo: ByteArray? = null,
    val photoError: String? = null,
    val error: String? = null,
    val working: Boolean = false,
    val message: String? = null,
    val entities: List<EntidadResponsable>? = null,
    val entitiesError: String? = null,
)

/**
 * Modo Validador (PT-25): bandeja con pull-to-refresh (el tiempo real es opcional en el teléfono) y acciones. Un aviso
 * «Nuevo reporte para revisar» tocado (PT-47) abre ese reporte.
 */
@HiltViewModel
class ValidadorViewModel @Inject constructor(
    private val repository: ValidadorRepository,
    private val catalog: CatalogRepository,
    router: NotificationRouter,
) : ViewModel() {

    private val _inbox = MutableStateFlow(InboxUi())
    val inbox: StateFlow<InboxUi> = _inbox.asStateFlow()
    private val _detail = MutableStateFlow<DetailUi?>(null)
    val detail: StateFlow<DetailUi?> = _detail.asStateFlow()
    private val _types = MutableStateFlow<List<TipoIncidente>>(emptyList())
    val types: StateFlow<List<TipoIncidente>> = _types.asStateFlow()

    init {
        refresh()
        viewModelScope.launch {
            (catalog.load() as? ApiResult.Ok)?.let { ok -> _types.value = ok.data.categorias.flatMap { it.tipos } }
        }
        viewModelScope.launch {
            router.target.filterIsInstance<NotificationTarget.ReportePendiente>().collect { target ->
                router.consume(target)
                open(target.idIncidente)
            }
        }
    }

    fun select(bandeja: Bandeja) {
        if (bandeja == _inbox.value.bandeja) return
        _inbox.update { InboxUi(bandeja = bandeja) }
        refresh()
    }

    fun refresh() {
        val bandeja = _inbox.value.bandeja
        _inbox.update { it.copy(loading = true, error = null) }
        viewModelScope.launch {
            when (val r = repository.inbox(bandeja)) {
                is ApiResult.Ok -> _inbox.update { it.copy(loading = false, items = r.data.items, total = r.data.total, sinRemapear = r.data.restriccionesSinRemapear) }
                is ApiResult.Problem -> _inbox.update { it.copy(loading = false, error = r.message) }
                is ApiResult.Network -> _inbox.update { it.copy(loading = false, error = r.message) }
            }
        }
    }

    fun open(id: String) {
        _detail.value = DetailUi(id)
        viewModelScope.launch {
            when (val r = repository.detail(id)) {
                is ApiResult.Ok -> {
                    _detail.update { it?.copy(loading = false, data = r.data) }
                    if (r.data.incidente.tieneFoto) loadPhoto(id)
                }
                is ApiResult.Problem -> _detail.update { it?.copy(loading = false, error = r.message) }
                is ApiResult.Network -> _detail.update { it?.copy(loading = false, error = r.message) }
            }
        }
    }

    private suspend fun loadPhoto(id: String) {
        when (val r = repository.photo(id)) {
            is ApiResult.Ok -> _detail.update { if (it?.id == id) it.copy(photo = r.data) else it }
            is ApiResult.Problem -> _detail.update { if (it?.id == id) it.copy(photoError = r.message) else it }
            is ApiResult.Network -> _detail.update { if (it?.id == id) it.copy(photoError = r.message) else it }
        }
    }

    fun close() {
        _detail.value = null
    }

    /** Valida con el tipo elegido; [hours] null = la vigencia por defecto del tipo. */
    fun validate(original: IncidenteEquipo, chosen: TipoIncidente, hours: Double?, untilResolved: Boolean): String? {
        val (request, error) = buildValidarRequest(original.idTipo, chosen, hours, untilResolved)
        if (request == null) return error ?: ValidadorMessages.HORAS_INVALIDAS
        act("Validado.") { repository.validate(original.id, request) }
        return null
    }

    fun reject(id: String, motivo: String?) = act("Rechazado: no se publica.") { repository.reject(id, motivo) }

    fun merge(id: String, destinoId: String, destinoCodigo: String) = act("Fusionado con $destinoCodigo.") { repository.merge(id, destinoId) }

    fun resolve(id: String) = act("Resuelto: se levantaron sus restricciones.") { repository.resolve(id) }

    fun derive(id: String, entidad: EntidadResponsable) = act("Derivado a ${entidad.nombre}.") { repository.derive(id, entidad.idEntidad) }

    fun loadEntities() {
        _detail.update { it?.copy(entities = null, entitiesError = null) }
        viewModelScope.launch {
            when (val r = repository.entities()) {
                is ApiResult.Ok -> _detail.update { it?.copy(entities = r.data, entitiesError = if (r.data.isEmpty()) ValidadorMessages.SIN_ENTIDADES else null) }
                is ApiResult.Problem -> _detail.update { it?.copy(entities = emptyList(), entitiesError = r.message) }
                is ApiResult.Network -> _detail.update { it?.copy(entities = emptyList(), entitiesError = r.message) }
            }
        }
    }

    private fun act(success: String, block: suspend () -> ApiResult<IncidenteEquipo>) {
        _detail.update { it?.copy(working = true, message = null) }
        viewModelScope.launch {
            when (val r = block()) {
                is ApiResult.Ok -> {
                    _detail.update { d -> d?.copy(working = false, message = success, data = d.data?.copy(incidente = r.data, sugerenciaFusion = null)) }
                    refresh()
                }
                is ApiResult.Problem -> _detail.update { it?.copy(working = false, message = r.message) }
                is ApiResult.Network -> _detail.update { it?.copy(working = false, message = r.message) }
            }
        }
    }
}
