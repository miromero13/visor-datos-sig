package com.visordatossig.alerta.ui.modes

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.map.BBox
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.network.ApiResult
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
)

data class MapUi(
    val incidents: List<PublicIncident> = emptyList(),
    val incidentsError: String? = null,
    val selected: PublicIncident? = null,
)

object CiudadanoCopy {
    const val NEEDS_LOCATION = "Activá la ubicación para calcular la ruta desde donde estás."
    const val SEARCH_MIN = 3
    const val DEBOUNCE_MS = 400L
}

/**
 * Mapa ciudadano: incidentes validados de la vista (`GET /api/public/incidentes?bbox=`) y ruta segura (PT-24) desde la
 * ubicación actual hasta el destino de Photon.
 */
@HiltViewModel
class CiudadanoViewModel @Inject constructor(
    private val incidents: PublicIncidentsRepository,
    private val routes: RouteRepository,
    private val location: LocationProvider,
) : ViewModel() {

    private val _map = MutableStateFlow(MapUi())
    val map: StateFlow<MapUi> = _map.asStateFlow()
    private val _route = MutableStateFlow(RouteUi())
    val route: StateFlow<RouteUi> = _route.asStateFlow()

    /** Última cámara, para volver al mismo lugar después del reporte o de «Mis reportes». */
    var camera: MapCamera? = null
        private set

    private var lastBox: BBox? = null
    private var incidentsJob: Job? = null
    private var searchJob: Job? = null
    private var routeJob: Job? = null

    fun onCameraIdle(box: BBox, camera: MapCamera) {
        this.camera = camera
        lastBox = box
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
            is ApiResult.Ok -> _map.update { it.copy(incidents = r.data, incidentsError = null) }
            is ApiResult.Problem -> _map.update { it.copy(incidentsError = r.message) }
            is ApiResult.Network -> _map.update { it.copy(incidentsError = r.message) }
        }
    }

    fun select(incident: PublicIncident?) = _map.update { it.copy(selected = incident) }

    fun openSearch() = _route.update { it.copy(searchOpen = true) }

    fun closeSearch() = _route.update { it.copy(searchOpen = false) }

    fun onQueryChange(query: String) {
        _route.update { it.copy(query = query, searchError = null) }
        searchJob?.cancel()
        if (query.trim().length < CiudadanoCopy.SEARCH_MIN) {
            _route.update { it.copy(results = emptyList(), searching = false) }
            return
        }
        searchJob = viewModelScope.launch {
            delay(CiudadanoCopy.DEBOUNCE_MS)
            _route.update { it.copy(searching = true) }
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
            val outcome = if (origin == null) RouteOutcome.Error(CiudadanoCopy.NEEDS_LOCATION)
            else routes.route(origin, com.visordatossig.alerta.route.LatLon(destination.lat, destination.lon))
            _route.update { it.copy(computing = false, outcome = outcome) }
        }
    }

    fun clearRoute() {
        routeJob?.cancel()
        _route.update { RouteUi(query = it.query, results = it.results) }
    }
}
