package com.visordatossig.alerta.ui.modes

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.clima.ClimaRepository
import com.visordatossig.alerta.clima.RainBanner
import com.visordatossig.alerta.clima.rainBanner
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.report.CatalogRepository
import com.visordatossig.alerta.map.BBox
import com.visordatossig.alerta.map.FavoriteMarker
import com.visordatossig.alerta.map.IncidentLocator
import com.visordatossig.alerta.map.LocateResult
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.route.SearchResult
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class RouteUi(
    val searchOpen: Boolean = false,
    val query: String = "",
    val searching: Boolean = false,
    val results: List<Place> = emptyList(),
    val searchError: String? = null,
    val destination: Place? = null,
    val computing: Boolean = false,
    val outcome: RouteOutcome? = null,
    /** Lugares guardados, ofrecidos como destinos rápidos (PT-24). */
    val saved: List<LugarGuardado> = emptyList(),
    val savedError: String? = null,
)

data class MapUi(
    val incidents: List<PublicIncident> = emptyList(),
    val incidentsError: String? = null,
    val selected: PublicIncident? = null,
    /** Punto al que se mueve la cámara (el incidente de un aviso tocado). */
    val focusOn: LatLon? = null,
    /** Aviso de un solo uso sobre el mapa (por ejemplo, el incidente del aviso ya no está publicado). */
    val notice: String? = null,
    /** Reporte propio que se abre en «Mis reportes» (aviso «Cambio de estado de tu reporte» tocado, T29). */
    val openReport: String? = null,
    /** Centro de la vista: el panel del radar ordena los incidentes por distancia a este punto. */
    val center: LatLon? = null,
    /** Ya hubo al menos una respuesta de incidentes para la vista (antes, el panel muestra «Cargando…»). */
    val incidentsLoaded: Boolean = false,
    /** La última lectura falló por falta de conexión (no por un error de la API): se siguen mostrando los anteriores. */
    val incidentsOffline: Boolean = false,
)

/** Lo que dice la búsqueda de destino debajo del campo (S22, S24). */
sealed interface SearchHint {
    /** Esperando la pausa al escribir o la respuesta de Photon: «Buscando…». */
    data object Searching : SearchHint
    /** No se pudo buscar (sin red, respuesta ilegible, 429, 5xx): banner de error. */
    data class Error(val message: String) : SearchHint
    /** Photon respondió sin resultados y ningún lugar guardado coincide: «No encontramos ese lugar…». */
    data object NotFound : SearchHint
    /** Campo vacío y sin lugares guardados: «Escribí una calle…». */
    data object Prompt : SearchHint
    data object None : SearchHint
}

/** [savedMatches]: lugares guardados que coinciden con lo escrito (se muestran aparte). */
fun searchHint(route: RouteUi, savedMatches: Int): SearchHint {
    val typed = route.query.trim().length
    return when {
        route.searching -> SearchHint.Searching
        route.searchError != null -> SearchHint.Error(route.searchError)
        typed >= CiudadanoCopy.SEARCH_MIN && route.results.isEmpty() && savedMatches == 0 -> SearchHint.NotFound
        typed == 0 && savedMatches == 0 -> SearchHint.Prompt
        else -> SearchHint.None
    }
}

object CiudadanoCopy {
    const val NEEDS_LOCATION = "Activá la ubicación para calcular la ruta desde donde estás."
    const val SEARCH_MIN = 3
    const val DEBOUNCE_MS = 400L
}

/**
 * Mapa ciudadano: incidentes validados de la vista (`GET /api/public/incidentes?bbox=`) y ruta segura (PT-24) desde la
 * ubicación actual hasta el destino de Photon o un lugar guardado. Un aviso «cerca de tu lugar guardado» tocado
 * (PT-28) abre su incidente.
 */
@HiltViewModel
class CiudadanoViewModel @Inject constructor(
    private val incidents: PublicIncidentsRepository,
    private val routes: RouteRepository,
    private val location: LocationProvider,
    private val places: PlacesRepository,
    private val locator: IncidentLocator,
    router: NotificationRouter,
    /** Equipo sin conexión (D43): ruta calculada en el teléfono con la copia guardada. Null para la ciudadanía. */
    private val offline: OfflineRouteFallback,
    /** Alerta de lluvia pública (`GET /api/public/clima/alerta`) para el aviso del radar. */
    private val clima: ClimaRepository,
    /** Catálogo de tipos para el selector de «Reportar» (mantener presionado). */
    private val catalog: CatalogRepository,
) : ViewModel() {

    private val _map = MutableStateFlow(MapUi())
    val map: StateFlow<MapUi> = _map.asStateFlow()
    private val _route = MutableStateFlow(RouteUi())
    val route: StateFlow<RouteUi> = _route.asStateFlow()
    private val _rain = MutableStateFlow<RainBanner?>(null)
    /** Aviso de lluvia del radar: solo con una alerta vigente; si la lectura falla, no se muestra nada. */
    val rain: StateFlow<RainBanner?> = _rain.asStateFlow()
    private val _picker = MutableStateFlow(PickerUi())
    val picker: StateFlow<PickerUi> = _picker.asStateFlow()
    private var rainJob: Job? = null

    /** Última cámara, para volver al mismo lugar después del reporte o de «Mis reportes». */
    var camera: MapCamera? = null
        private set

    private var lastBox: BBox? = null
    private var incidentsJob: Job? = null
    private var searchJob: Job? = null
    private var routeJob: Job? = null

    init {
        viewModelScope.launch {
            router.target.filterIsInstance<NotificationTarget.IncidenteCerca>().collect { target ->
                router.consume(target)
                showIncident(target.idIncidente)
            }
        }
        viewModelScope.launch {
            router.target.filterIsInstance<NotificationTarget.CambioEstadoReporte>().collect { target ->
                router.consume(target)
                _map.update { it.copy(openReport = target.idIncidente) }
            }
        }
    }

    /** La pantalla ya abrió «Mis reportes» con el reporte del aviso. */
    fun reportOpened() = _map.update { it.copy(openReport = null) }

    private suspend fun showIncident(id: String) {
        _map.update { it.copy(notice = null) }
        when (val r = locator.locate(id)) {
            is LocateResult.Found -> _map.update {
                it.copy(selected = r.incident, focusOn = LatLon(r.incident.lat, r.incident.lon), notice = null)
            }
            is LocateResult.NotFound -> _map.update { it.copy(notice = r.message) }
        }
    }

    fun dismissNotice() = _map.update { it.copy(notice = null) }

    /** La cámara ya se movió al punto pedido. */
    fun focusHandled() = _map.update { it.copy(focusOn = null) }

    fun onCameraIdle(box: BBox, camera: MapCamera) {
        this.camera = camera
        lastBox = box
        _map.update { it.copy(center = camera.center) }
        incidentsJob?.cancel()
        incidentsJob = viewModelScope.launch {
            delay(CiudadanoCopy.DEBOUNCE_MS)
            loadIncidents(box)
        }
    }

    fun refreshIncidents() {
        lastBox?.let { box -> viewModelScope.launch { loadIncidents(box) } }
    }

    private suspend fun loadIncidents(box: BBox) {
        when (val r = incidents.load(box)) {
            is ApiResult.Ok -> _map.update { it.copy(incidents = r.data, incidentsError = null, incidentsLoaded = true, incidentsOffline = false) }
            is ApiResult.Problem -> _map.update { it.copy(incidentsError = r.message, incidentsLoaded = true, incidentsOffline = false) }
            is ApiResult.Network -> _map.update { it.copy(incidentsError = r.message, incidentsLoaded = true, incidentsOffline = true) }
        }
    }

    /** Lee la alerta de lluvia pública; la pantalla la pide al mostrarse el radar. */
    fun loadRain() {
        rainJob?.cancel()
        rainJob = viewModelScope.launch {
            _rain.value = when (val r = clima.alerta()) {
                is ApiResult.Ok -> rainBanner(r.data)
                is ApiResult.Problem, is ApiResult.Network -> null
            }
        }
    }

    /** Mantener presionado «Reportar»: selector con los tipos del catálogo. */
    fun openPicker() {
        _picker.update { it.copy(open = true, loading = it.sections.isEmpty(), error = null) }
        if (_picker.value.sections.isNotEmpty()) return
        viewModelScope.launch {
            when (val r = catalog.load()) {
                is ApiResult.Ok -> _picker.update { it.copy(loading = false, sections = ReportPicker.sections(r.data), error = null) }
                is ApiResult.Problem -> _picker.update { it.copy(loading = false, error = r.message) }
                is ApiResult.Network -> _picker.update { it.copy(loading = false, error = r.message) }
            }
        }
    }

    fun closePicker() = _picker.update { it.copy(open = false) }

    fun select(incident: PublicIncident?) = _map.update { it.copy(selected = incident) }

    fun openSearch() {
        _route.update { it.copy(searchOpen = true) }
        loadSaved()
    }

    fun closeSearch() = _route.update { it.copy(searchOpen = false) }

    /** Lugares guardados: destinos rápidos de la búsqueda (PT-24) y marcadores del mapa (S26). */
    fun loadSaved() {
        viewModelScope.launch {
            when (val r = places.list()) {
                is ApiResult.Ok -> _route.update { it.copy(saved = r.data.items, savedError = null) }
                is ApiResult.Problem -> _route.update { it.copy(savedError = r.message) }
                is ApiResult.Network -> _route.update { it.copy(savedError = r.message) }
            }
        }
    }

    /** S26: un lugar guardado tocado en el mapa pasa a ser el destino. */
    fun chooseFavorite(marker: FavoriteMarker) = chooseDestination(Favoritos.place(marker))

    fun onQueryChange(query: String) {
        searchJob?.cancel()
        if (query.trim().length < CiudadanoCopy.SEARCH_MIN) {
            _route.update { it.copy(query = query, searchError = null, results = emptyList(), searching = false) }
            return
        }
        // «Buscando…» desde la tecla, no desde que vence la pausa: mientras tanto no hay respuesta que diga «No encontramos».
        _route.update { it.copy(query = query, searchError = null, searching = true) }
        searchJob = viewModelScope.launch {
            delay(CiudadanoCopy.DEBOUNCE_MS)
            when (val r = routes.search(query)) {
                is SearchResult.Ok -> _route.update { it.copy(searching = false, results = r.places) }
                is SearchResult.Error -> _route.update { it.copy(searching = false, searchError = r.message) }
            }
        }
    }

    fun chooseDestination(place: Place) {
        _route.update { it.copy(destination = place, searchOpen = false, outcome = null) }
        computeRoute()
    }

    fun computeRoute() {
        val destination = _route.value.destination ?: return
        routeJob?.cancel()
        _route.update { it.copy(computing = true, outcome = null) }
        routeJob = viewModelScope.launch {
            val origin = location.current()
            val target = LatLon(destination.lat, destination.lon)
            val outcome = if (origin == null) RouteOutcome.Error(CiudadanoCopy.NEEDS_LOCATION)
            // Con maniobras (S26): «Iniciar viaje» arranca sin volver a pedir la ruta.
            else routes.route(origin, target, steps = true).let { online ->
                // Sin conexión con la API, el equipo calcula en el teléfono (D43); la ciudadanía ve el error de siempre.
                if (online is RouteOutcome.Error && online.unreachable) offline.route(origin, target) ?: online else online
            }
            _route.update { it.copy(computing = false, outcome = outcome) }
        }
    }

    fun clearRoute() {
        routeJob?.cancel()
        _route.update { RouteUi(query = it.query, results = it.results, saved = it.saved) }
    }
}
