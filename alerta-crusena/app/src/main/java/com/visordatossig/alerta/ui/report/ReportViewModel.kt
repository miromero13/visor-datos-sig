package com.visordatossig.alerta.ui.report

import android.content.Context
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.report.CatalogRepository
import com.visordatossig.alerta.report.PhotoProcessor
import com.visordatossig.alerta.report.ReportDraft
import com.visordatossig.alerta.report.ReportRepository
import com.visordatossig.alerta.report.SafetyNotice
import com.visordatossig.alerta.report.SubmitOutcome
import com.visordatossig.alerta.report.safetyNoticeFor
import com.visordatossig.alerta.route.LatLon
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID
import javax.inject.Inject

enum class ReportStep { Category, Safety, Type, Form, Done }

data class ReportUi(
    val catalog: CatalogoData? = null,
    val catalogLoading: Boolean = true,
    val catalogError: String? = null,
    val categoria: CategoriaIncidente? = null,
    val tipo: TipoIncidente? = null,
    val safetyAcknowledged: Boolean = false,
    val location: LatLon? = null,
    val locating: Boolean = false,
    val locationMessage: String? = null,
    val photoPath: String? = null,
    val processingPhoto: Boolean = false,
    val photoError: String? = null,
    val descripcion: String = "",
    val submitting: Boolean = false,
    val result: SubmitOutcome? = null,
    val error: String? = null,
) {
    /** El aviso que corresponde ahora: el de la categoría Riesgo apenas se elige, o el del tipo después. */
    val notice: SafetyNotice?
        get() = categoria?.let { safetyNoticeFor(it, tipo, catalog?.avisoSeguridad) }

    val step: ReportStep
        get() = when {
            result is SubmitOutcome.Sent || result is SubmitOutcome.Queued -> ReportStep.Done
            categoria == null -> ReportStep.Category
            notice != null && !safetyAcknowledged -> ReportStep.Safety
            tipo == null -> ReportStep.Type
            else -> ReportStep.Form
        }

    val canSubmit: Boolean get() = tipo != null && location != null && !submitting && !processingPhoto

    /**
     * El tipo [idTipo] elegido en el selector de «Reportar» (S22), con su categoría. Riesgo sigue pasando por el aviso de
     * seguridad ([step]). Sin catálogo o con un tipo que no está, el formulario queda igual.
     */
    fun withTipo(idTipo: Int): ReportUi {
        val categoria = catalog?.categorias?.firstOrNull { c -> c.tipos.any { it.idTipo == idTipo } } ?: return this
        return copy(categoria = categoria, tipo = categoria.tipos.first { it.idTipo == idTipo }, safetyAcknowledged = false, error = null)
    }
}

object ReportCopy {
    const val NO_LOCATION = "No pudimos leer tu ubicación. Activá el GPS o mové el mapa hasta el lugar del incidente."
    const val PHOTO_FAILED = "No pudimos preparar la foto. Probá sacarla de nuevo."

    /** Largo de la descripción en la app (01 «Radar de calle»); la API acepta hasta 500. */
    const val DESCRIPCION_MAX = 280

    fun limitarDescripcion(text: String): String = text.take(DESCRIPCION_MAX)

    fun contador(text: String): String = "${text.length}/$DESCRIPCION_MAX"
}

/** Reporte ciudadano (PT-23): tipo del catálogo, ubicación por GPS ajustable en el mapa, foto opcional y descripción. */
@HiltViewModel
class ReportViewModel @Inject constructor(
    private val catalog: CatalogRepository,
    private val reports: ReportRepository,
    private val location: LocationProvider,
    private val photos: PhotoProcessor,
    @ApplicationContext private val context: Context,
) : ViewModel() {

    private val _ui = MutableStateFlow(ReportUi())
    val ui: StateFlow<ReportUi> = _ui.asStateFlow()

    init {
        loadCatalog()
        viewModelScope.launch { reports.scheduleIfPending() }
    }

    fun loadCatalog() {
        _ui.update { it.copy(catalogLoading = true, catalogError = null) }
        viewModelScope.launch {
            when (val r = catalog.load()) {
                is ApiResult.Ok -> {
                    _ui.update { it.copy(catalog = r.data, catalogLoading = false) }
                    pendingTipo?.let(::preselect)
                }
                is ApiResult.Problem -> _ui.update { it.copy(catalogLoading = false, catalogError = r.message) }
                is ApiResult.Network -> _ui.update { it.copy(catalogLoading = false, catalogError = r.message) }
            }
        }
    }

    /** Tipo pendiente del selector de «Reportar», si llegó antes que el catálogo. */
    private var pendingTipo: Int? = null

    /**
     * Abre el formulario con el tipo elegido en el selector de «Reportar» (S22): empieza un reporte nuevo (la foto de
     * un formulario anterior se borra) y busca la ubicación.
     */
    fun preselect(idTipo: Int) {
        if (_ui.value.catalog == null) {
            pendingTipo = idTipo
            return
        }
        pendingTipo = null
        removePhoto()
        _ui.update { ReportUi(catalog = it.catalog, catalogLoading = false, location = it.location).withTipo(idTipo) }
        if (_ui.value.tipo != null && _ui.value.location == null) locate()
    }

    fun chooseCategory(categoria: CategoriaIncidente) = _ui.update { it.copy(categoria = categoria, tipo = null, safetyAcknowledged = false) }

    fun acknowledgeSafety() = _ui.update { it.copy(safetyAcknowledged = true) }

    fun chooseType(tipo: TipoIncidente) {
        _ui.update {
            // Un tipo con aviso propio (fuera de Riesgo) vuelve a mostrar el aviso antes del formulario.
            val needsNotice = it.categoria?.let { c -> safetyNoticeFor(c, null, it.catalog?.avisoSeguridad) } == null &&
                it.categoria?.let { c -> safetyNoticeFor(c, tipo, it.catalog?.avisoSeguridad) } != null
            it.copy(tipo = tipo, safetyAcknowledged = it.safetyAcknowledged && !needsNotice, error = null)
        }
        if (_ui.value.location == null) locate()
    }

    fun back() = _ui.update {
        when (it.step) {
            ReportStep.Form -> it.copy(tipo = null, error = null)
            ReportStep.Type, ReportStep.Safety -> it.copy(categoria = null, tipo = null, safetyAcknowledged = false)
            else -> it
        }
    }

    fun locate() {
        _ui.update { it.copy(locating = true, locationMessage = null) }
        viewModelScope.launch {
            val here = location.current()
            _ui.update { it.copy(locating = false, location = here ?: it.location, locationMessage = if (here == null) ReportCopy.NO_LOCATION else null) }
        }
    }

    /** El centro del mapa del formulario: la persona ajusta el punto moviendo el mapa. */
    fun setLocation(point: LatLon) = _ui.update { it.copy(location = point, locationMessage = null) }

    fun setDescription(text: String) = _ui.update { it.copy(descripcion = ReportCopy.limitarDescripcion(text)) }

    /** Achica y recomprime la captura de CameraX; la guarda en el almacenamiento privado (sobrevive hasta el envío). */
    fun onPhotoCaptured(capture: File) {
        _ui.update { it.copy(processingPhoto = true, photoError = null) }
        viewModelScope.launch {
            val destination = File(File(context.filesDir, "reportes"), "${UUID.randomUUID()}.jpg")
            val ok = withContext(Dispatchers.IO) { photos.compress(capture, destination) }
            val previous = _ui.value.photoPath
            if (ok) {
                previous?.let { withContext(Dispatchers.IO) { File(it).delete() } }
                _ui.update { it.copy(processingPhoto = false, photoPath = destination.path) }
            } else {
                _ui.update { it.copy(processingPhoto = false, photoError = ReportCopy.PHOTO_FAILED) }
            }
        }
    }

    fun removePhoto() {
        val path = _ui.value.photoPath ?: return
        _ui.update { it.copy(photoPath = null) }
        viewModelScope.launch(Dispatchers.IO) { File(path).delete() }
    }

    fun submit() {
        val state = _ui.value
        val tipo = state.tipo ?: return
        val point = state.location ?: run {
            _ui.update { it.copy(error = ReportCopy.NO_LOCATION) }
            return
        }
        _ui.update { it.copy(submitting = true, error = null) }
        viewModelScope.launch {
            val outcome = reports.submit(ReportDraft(tipo.idTipo, tipo.nombre, point.lat, point.lon, state.descripcion, state.photoPath))
            _ui.update {
                when (outcome) {
                    is SubmitOutcome.Rejected -> it.copy(submitting = false, error = outcome.message)
                    // La foto pasó a la cola: ya no es del formulario.
                    else -> it.copy(submitting = false, result = outcome, photoPath = null)
                }
            }
        }
    }

    /** Empieza otro reporte con el mismo catálogo y la última ubicación. */
    fun reset() = _ui.update { ReportUi(catalog = it.catalog, catalogLoading = false, location = it.location) }

    override fun onCleared() {
        // Una foto de un formulario abandonado no queda en el teléfono.
        _ui.value.photoPath?.let { File(it).delete() }
    }
}
