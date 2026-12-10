package com.visordatossig.alerta.ui.cuadrilla

import android.content.Context
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.cuadrilla.CuadrillaMessages
import com.visordatossig.alerta.cuadrilla.CuadrillaRepository
import com.visordatossig.alerta.cuadrilla.ExecutionDraft
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.ExecutionSubmitOutcome
import com.visordatossig.alerta.cuadrilla.ModoCuadrilla
import com.visordatossig.alerta.cuadrilla.ModoCuadrillaStore
import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.report.PhotoProcessor
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.session.SharedPreferencesStorage
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID
import javax.inject.Inject

/** Pantallas del modo Cuadrilla, las mismas en «Turno en una pantalla» (02) y «Manos libres» (03). */
enum class CuadrillaPane(val ownsTopBar: Boolean) {
    Orders(false),
    Detail(true),
    Execute(true),
    Queue(true),
}

data class OrderDetailUi(
    val order: OrdenCuadrilla,
    val loadingDetail: Boolean = false,
    val detailError: String? = null,
    val routing: Boolean = false,
    val origin: LatLon? = null,
    val route: RouteOutcome? = null,
    val routeMessage: String? = null,
)

data class ExecutionFormUi(
    val order: OrdenCuadrilla,
    val resultado: ExecutionResult? = null,
    val observacion: String = "",
    val gps: LatLon? = null,
    val locating: Boolean = false,
    val gpsMessage: String? = null,
    val photoPath: String? = null,
    val processingPhoto: Boolean = false,
    val photoError: String? = null,
    val submitting: Boolean = false,
    val error: String? = null,
) {
    val canSubmit: Boolean get() = resultado != null && !submitting && !processingPhoto
}

data class CuadrillaUi(
    val pane: CuadrillaPane = CuadrillaPane.Orders,
    val modo: ModoCuadrilla = ModoCuadrilla.Turno,
    val focusedIndex: Int = 0,
    val loading: Boolean = true,
    val orders: List<OrdenCuadrilla> = emptyList(),
    val error: String? = null,
    val message: String? = null,
    /** [message] avisa que la orden se quitó (reasignada, cancelada o ajena: 403/404/409). */
    val ordenQuitada: Boolean = false,
    val detail: OrderDetailUi? = null,
    val execution: ExecutionFormUi? = null,
    val unsent: List<PendingExecution> = emptyList(),
    val retryingQueue: Boolean = false,
) {
    /** «Manos libres» (03): objetivos enormes y una orden por vez. */
    val handsFree: Boolean get() = modo == ModoCuadrilla.ManosLibres
}

/**
 * Modo Cuadrilla (Etapa 7, PT-27): órdenes propias (`GET /api/cuadrillas/mis-ordenes`), detalle con mapa y ruta segura
 * (en línea o sin conexión con `alerta-core` de T28), ejecución (`Resuelto`, `NoResuelto`, `Observado`, foto y GPS) y
 * cola sin conexión con una clave de idempotencia por ejecución. Un aviso «Orden asignada» tocado (S28) refresca las
 * órdenes y abre esa orden, en el modo de cuadrilla elegido; si ya no está en la lista, lo avisa y se queda en ella.
 */
@HiltViewModel
class CuadrillaViewModel(
    private val cuadrilla: CuadrillaRepository,
    private val routeRepository: RouteRepository,
    private val offlineRoute: OfflineRouteFallback,
    private val location: LocationProvider,
    private val photos: PhotoProcessor,
    private val photoDir: File,
    private val modos: ModoCuadrillaStore,
    private val router: NotificationRouter,
) : ViewModel() {

    @Inject
    constructor(
        cuadrilla: CuadrillaRepository,
        routeRepository: RouteRepository,
        offlineRoute: OfflineRouteFallback,
        location: LocationProvider,
        photos: PhotoProcessor,
        router: NotificationRouter,
        @ApplicationContext context: Context,
    ) : this(
        cuadrilla,
        routeRepository,
        offlineRoute,
        location,
        photos,
        File(context.filesDir, "cuadrilla-fotos"),
        ModoCuadrillaStore(SharedPreferencesStorage(context, ModoCuadrillaStore.PREFS)),
        router,
    )

    private val _ui = MutableStateFlow(CuadrillaUi(modo = modos.leer()))
    val ui: StateFlow<CuadrillaUi> = _ui.asStateFlow()

    private var detailJob: Job? = null
    private var routeJob: Job? = null

    init {
        refreshOrders()
        viewModelScope.launch { cuadrilla.scheduleIfPending() }
        viewModelScope.launch {
            cuadrilla.unsent.collect { list ->
                _ui.update { it.copy(unsent = list) }
            }
        }
        viewModelScope.launch {
            router.target.filterIsInstance<NotificationTarget.OrdenAsignada>().collect { target ->
                // Se consume antes de abrir: una pantalla nueva (rotación) no vuelve a abrirla.
                router.consume(target)
                openAssignedOrder(target.idOrden)
            }
        }
    }

    /** Aviso tocado: refresca las órdenes y abre [idOrden]; sin conexión, la busca en la lista ya cargada. */
    private suspend fun openAssignedOrder(idOrden: String) {
        val refreshed = loadOrders()
        val order = (refreshed ?: _ui.value.orders).firstOrNull { it.id == idOrden }
        if (order != null) {
            backToOrders()
            _ui.update { ui ->
                val index = ui.orders.indexOfFirst { it.id == idOrden }
                if (index >= 0) ui.copy(focusedIndex = index) else ui
            }
            openOrder(order)
        } else if (refreshed != null) {
            backToOrders()
            _ui.update { it.copy(message = ORDEN_NO_ASIGNADA, ordenQuitada = true) }
        }
        // Sin refrescar y sin la orden en la lista: queda el error de carga (no se afirma que se reasignó).
    }

    /** Cambia entre «Turno en una pantalla» y «Manos libres» y lo guarda para la próxima vez. */
    fun setModo(modo: ModoCuadrilla) {
        modos.elegir(modo)
        _ui.update { it.copy(modo = modo) }
    }

    /** Interruptor anterior «Botones grandes (manos libres)»: equivale a elegir el modo. */
    fun setHandsFree(enabled: Boolean) = setModo(if (enabled) ModoCuadrilla.ManosLibres else ModoCuadrilla.Turno)

    fun focusOrder(index: Int) = _ui.update { ui ->
        if (index in ui.orders.indices) ui.copy(focusedIndex = index) else ui
    }

    fun nextFocusedOrder() = _ui.update { ui ->
        if (ui.orders.isEmpty()) ui else ui.copy(focusedIndex = (ui.focusedIndex + 1) % ui.orders.size)
    }

    fun dismissMessage() = _ui.update { it.copy(message = null, ordenQuitada = false) }

    fun refreshOrders() {
        viewModelScope.launch { loadOrders() }
    }

    /** Carga las órdenes propias; devuelve la lista ordenada, o null si el servidor no la dio. */
    private suspend fun loadOrders(): List<OrdenCuadrilla>? {
        _ui.update { it.copy(loading = true, error = null) }
        return when (val r = cuadrilla.myOrders()) {
            is ApiResult.Ok -> {
                val sorted = ordenarOrdenes(r.data)
                _ui.update { ui ->
                    val nextIndex = if (sorted.isEmpty()) 0 else ui.focusedIndex.coerceIn(0, sorted.lastIndex)
                    ui.copy(loading = false, orders = sorted, focusedIndex = nextIndex, error = null)
                }
                sorted
            }
            is ApiResult.Problem -> {
                _ui.update { it.copy(loading = false, error = r.message) }
                null
            }
            is ApiResult.Network -> {
                _ui.update { it.copy(loading = false, error = r.message) }
                null
            }
        }
    }

    fun openQueue() = _ui.update { it.copy(pane = CuadrillaPane.Queue, message = null, ordenQuitada = false) }

    fun backToOrders() {
        detailJob?.cancel()
        routeJob?.cancel()
        cleanupDraftPhoto()
        _ui.update { it.copy(pane = CuadrillaPane.Orders, detail = null, execution = null) }
    }

    fun backToDetail() {
        cleanupDraftPhoto()
        _ui.update { ui ->
            if (ui.detail != null) ui.copy(pane = CuadrillaPane.Detail, execution = null)
            else ui.copy(pane = CuadrillaPane.Orders, execution = null)
        }
    }

    fun openOrder(order: OrdenCuadrilla) {
        detailJob?.cancel()
        routeJob?.cancel()
        _ui.update {
            it.copy(
                pane = CuadrillaPane.Detail,
                message = null,
                ordenQuitada = false,
                detail = OrderDetailUi(order = order, loadingDetail = true),
            )
        }
        detailJob = viewModelScope.launch {
            when (val r = cuadrilla.orderDetail(order.id)) {
                is ApiResult.Ok -> _ui.update { ui ->
                    if (ui.detail?.order?.id != order.id) ui
                    else ui.copy(
                        detail = ui.detail.copy(order = r.data, loadingDetail = false, detailError = null),
                        orders = ui.orders.map { if (it.id == r.data.id) r.data else it },
                    )
                }
                is ApiResult.Problem -> {
                    if (r.status == 403 || r.status == 404) {
                        // Orden ajena, reasignada o eliminada: se quita de la lista y se informa en voseo.
                        _ui.update { ui ->
                            val remaining = ui.orders.filterNot { it.id == order.id }
                            ui.copy(
                                pane = CuadrillaPane.Orders,
                                detail = null,
                                execution = null,
                                orders = remaining,
                                focusedIndex = if (remaining.isEmpty()) 0 else ui.focusedIndex.coerceIn(0, remaining.lastIndex),
                                message = r.message,
                                ordenQuitada = true,
                            )
                        }
                    } else {
                        _ui.update { ui ->
                            ui.detail?.let { ui.copy(detail = it.copy(loadingDetail = false, detailError = r.message)) } ?: ui
                        }
                    }
                }
                is ApiResult.Network -> _ui.update { ui ->
                    // Sin señal: conservamos la orden ya cargada y seguimos permitiendo ruta offline y ejecución.
                    ui.detail?.let { ui.copy(detail = it.copy(loadingDetail = false, detailError = null)) } ?: ui
                }
            }
        }
        computeRouteForOrder(order)
    }

    fun recomputeRoute() {
        val order = _ui.value.detail?.order ?: return
        computeRouteForOrder(order)
    }

    private fun computeRouteForOrder(order: OrdenCuadrilla) {
        val inc = order.incidente ?: return
        val destination = LatLon(inc.lat, inc.lon)
        routeJob?.cancel()
        _ui.update { ui ->
            ui.detail?.let { ui.copy(detail = it.copy(routing = true, routeMessage = null)) } ?: ui
        }
        routeJob = viewModelScope.launch {
            val origin = location.current()
            if (origin == null) {
                _ui.update { ui ->
                    ui.detail?.let {
                        ui.copy(detail = it.copy(routing = false, routeMessage = "No pudimos leer tu GPS para calcular la ruta. Activá la ubicación y probá de nuevo."))
                    } ?: ui
                }
                return@launch
            }
            val online = routeRepository.route(origin, destination)
            val outcome = if (online is RouteOutcome.Error && online.unreachable) {
                offlineRoute.route(origin, destination) ?: online
            } else {
                online
            }
            _ui.update { ui ->
                if (ui.detail?.order?.id != order.id) ui
                else ui.copy(detail = ui.detail.copy(routing = false, origin = origin, route = outcome, routeMessage = null))
            }
        }
    }

    fun startExecution() {
        val order = _ui.value.detail?.order ?: return
        val existingOrigin = _ui.value.detail?.origin
        _ui.update {
            it.copy(
                pane = CuadrillaPane.Execute,
                execution = ExecutionFormUi(order = order, gps = existingOrigin),
            )
        }
        if (existingOrigin == null) captureGps()
    }

    fun selectResult(resultado: ExecutionResult) = updateExecution { it.copy(resultado = resultado, error = null) }

    fun setObservation(text: String) = updateExecution {
        it.copy(observacion = text.take(CuadrillaMessages.MAX_OBSERVACION), error = null)
    }

    fun captureGps() {
        if (_ui.value.execution == null) return
        updateExecution { it.copy(locating = true, gpsMessage = null) }
        viewModelScope.launch {
            val here = location.current()
            updateExecution {
                if (here == null) it.copy(locating = false, gpsMessage = "No pudimos leer el GPS. Podés enviar igual o volver a intentar.")
                else it.copy(locating = false, gps = here, gpsMessage = null)
            }
        }
    }

    fun onPhotoCaptured(source: File) {
        if (_ui.value.execution == null) {
            source.delete()
            return
        }
        updateExecution { it.copy(processingPhoto = true, photoError = null) }
        viewModelScope.launch {
            val dest = File(photoDir, "ej-${UUID.randomUUID()}.jpg")
            val ok = withContext(Dispatchers.IO) { photos.compress(source, dest) }
            updateExecution { form ->
                if (ok) {
                    form.photoPath?.let { File(it).delete() }
                    form.copy(photoPath = dest.path, processingPhoto = false, photoError = null)
                } else {
                    dest.delete()
                    form.copy(processingPhoto = false, photoError = "No pudimos preparar la foto. Probá sacarla de nuevo.")
                }
            }
        }
    }

    fun removePhoto() {
        val path = _ui.value.execution?.photoPath
        if (path != null) File(path).delete()
        updateExecution { it.copy(photoPath = null, photoError = null) }
    }

    fun submitExecution() {
        val form = _ui.value.execution ?: return
        val resultado = form.resultado ?: run {
            updateExecution { it.copy(error = "Elegí un resultado: Resuelto, No resuelto u Observado.") }
            return
        }
        if (form.submitting || form.processingPhoto) return
        updateExecution { it.copy(submitting = true, error = null) }
        viewModelScope.launch {
            val outcome = cuadrilla.submitExecution(
                ExecutionDraft(
                    idOrden = form.order.id,
                    ordenResumen = form.order.resumen(),
                    resultado = resultado,
                    observacion = form.observacion,
                    lat = form.gps?.lat,
                    lon = form.gps?.lon,
                    fotoPath = form.photoPath,
                )
            )
            when (outcome) {
                is ExecutionSubmitOutcome.Sent -> {
                    val updatedOrders = if (outcome.orden.abierta) {
                        _ui.value.orders.map { if (it.id == outcome.orden.id) outcome.orden else it }
                    } else {
                        _ui.value.orders.filterNot { it.id == outcome.orden.id }
                    }
                    val confirmText = if (resultado == ExecutionResult.Resuelto) {
                        "Orden completada. El incidente quedó resuelto y se levantó la restricción."
                    } else {
                        "Ejecución confirmada por el servidor."
                    }
                    _ui.update { ui ->
                        ui.copy(
                            pane = CuadrillaPane.Orders,
                            orders = updatedOrders,
                            focusedIndex = if (updatedOrders.isEmpty()) 0 else ui.focusedIndex.coerceIn(0, updatedOrders.lastIndex),
                            detail = null,
                            execution = null,
                            message = confirmText,
                            ordenQuitada = false,
                        )
                    }
                }
                is ExecutionSubmitOutcome.Queued -> {
                    _ui.update { ui ->
                        ui.copy(
                            pane = CuadrillaPane.Orders,
                            detail = null,
                            execution = null,
                            message = CuadrillaMessages.QUEUED,
                            ordenQuitada = false,
                        )
                    }
                }
                is ExecutionSubmitOutcome.Rejected -> {
                    if (outcome.status == 403 || outcome.status == 404 || outcome.status == 409) {
                        cleanupDraftPhoto()
                        val remaining = _ui.value.orders.filterNot { it.id == form.order.id }
                        _ui.update { ui ->
                            ui.copy(
                                pane = CuadrillaPane.Orders,
                                orders = remaining,
                                focusedIndex = if (remaining.isEmpty()) 0 else ui.focusedIndex.coerceIn(0, remaining.lastIndex),
                                detail = null,
                                execution = null,
                                message = outcome.message,
                                ordenQuitada = true,
                            )
                        }
                    } else {
                        updateExecution { it.copy(submitting = false, error = outcome.message) }
                    }
                }
            }
        }
    }

    fun retryQueueNow() {
        if (_ui.value.retryingQueue) return
        _ui.update { it.copy(retryingQueue = true, message = null, ordenQuitada = false) }
        viewModelScope.launch {
            val done = cuadrilla.retryNow()
            _ui.update {
                it.copy(
                    retryingQueue = false,
                    ordenQuitada = false,
                    message = if (done) "Cola sincronizada." else "Todavía quedan ejecuciones pendientes; se reintentan solas con señal.",
                )
            }
            if (done) refreshOrders()
        }
    }

    fun discardPending(execution: PendingExecution) {
        viewModelScope.launch { cuadrilla.discard(execution) }
    }

    private fun updateExecution(change: (ExecutionFormUi) -> ExecutionFormUi) =
        _ui.update { ui -> ui.execution?.let { ui.copy(execution = change(it)) } ?: ui }

    private fun cleanupDraftPhoto() {
        _ui.value.execution?.photoPath?.let { File(it).delete() }
    }

    companion object {
        /** Aviso tocado de una orden que ya no está en la lista (reasignada, cancelada o cerrada). */
        const val ORDEN_NO_ASIGNADA = "Esa orden ya no está asignada a tu cuadrilla."
    }
}
