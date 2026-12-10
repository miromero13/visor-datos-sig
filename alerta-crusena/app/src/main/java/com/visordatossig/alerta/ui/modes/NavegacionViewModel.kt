package com.visordatossig.alerta.ui.modes

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.nav.Announcements
import com.visordatossig.alerta.nav.CameraState
import com.visordatossig.alerta.nav.Course
import com.visordatossig.alerta.nav.Fix
import com.visordatossig.alerta.nav.Geo
import com.visordatossig.alerta.nav.GeometryManeuvers
import com.visordatossig.alerta.nav.IncidentOnRoute
import com.visordatossig.alerta.nav.IncidentsOnRoute
import com.visordatossig.alerta.nav.Instructions
import com.visordatossig.alerta.nav.Maneuver
import com.visordatossig.alerta.nav.ManeuverSource
import com.visordatossig.alerta.nav.NavRoute
import com.visordatossig.alerta.nav.OffRouteDetector
import com.visordatossig.alerta.nav.ReroutePolicy
import com.visordatossig.alerta.nav.RouteLine
import com.visordatossig.alerta.nav.RouteProgress
import com.visordatossig.alerta.nav.RouteSwitch
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.route.withLocalSafeFallback
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import java.time.Clock
import javax.inject.Inject

/** Lo que muestra la pantalla de viaje (S26). Los textos ya vienen en voseo y con el formato de Bolivia. */
data class NavUi(
    val active: Boolean = false,
    val destination: Place? = null,
    val route: List<LatLon> = emptyList(),
    val source: ManeuverSource? = null,
    /** Próxima maniobra (para el ícono del cartel). */
    val maneuver: Maneuver? = null,
    /** «Girá a la derecha por Av. Cañoto» o «Llegaste a destino». */
    val instruction: String? = null,
    /** «200 m». */
    val distanceToNext: String? = null,
    /** «Después: girá a la izquierda». */
    val thenText: String? = null,
    val remainingDistance: String? = null,
    val remainingTime: String? = null,
    /** Hora de llegada en Santa Cruz («14:32»). */
    val eta: String? = null,
    /** Calle por la que se va. */
    val street: String? = null,
    /** Incidentes validados alrededor de la ruta que falta (se dibujan en el mapa). */
    val incidentsNearby: List<PublicIncident> = emptyList(),
    /** «Incidente confirmado en tu ruta: …» del más cercano por delante. */
    val incidentAlert: String? = null,
    /** Sin conexión con la API: se sigue con la última ruta («Sin conexión: sin datos en vivo»). */
    val offline: Boolean = false,
    /** Ruta calculada fuera de la cobertura de incidentes (origen/destino fuera del grafo o API sin respuesta). */
    val withoutIncidentCoverage: Boolean = false,
    val coverageWarning: String? = null,
    /** Aviso de un solo uso («Recalculando: hay un corte confirmado en tu ruta»). */
    val notice: String? = null,
    val rerouting: Boolean = false,
    val offRoute: Boolean = false,
    val arrived: Boolean = false,
    val muted: Boolean = false,
    val camera: CameraState = CameraState(),
    val position: LatLon? = null,
    val courseDeg: Double? = null,
    val speedMps: Double? = null,
)

/**
 * Viaje en auto (S26): sigue al GPS sobre la ruta, dice las maniobras, detecta fuera de ruta (> 40 m por 8 s o
 * contramano) y pide otra ruta desde la posición, y cada 15 s (y al volver a la app o a tener red) revisa los incidentes
 * validados sobre la ruta y vuelve a pedir `POST /api/rutas`: si la API evita un incidente o un corte nuevo, cambia sola.
 * Pedidos de ruta: uno cada 15 s salvo fuera de ruta o incidente nuevo en la ruta (uno cada 10 s); un 429 hace esperar
 * (30 s, 60 s, … 5 min).
 */
@HiltViewModel
class NavegacionViewModel @Inject constructor(
    private val routes: RouteRepository,
    private val incidents: PublicIncidentsRepository,
    /** Sin API: ruta en el teléfono con la copia guardada (toda cuenta con sesión, S32); también revisa bloqueos. */
    private val offline: OfflineRouteFallback,
    private val clock: Clock,
) : ViewModel() {

    private val _ui = MutableStateFlow(NavUi())
    val ui: StateFlow<NavUi> = _ui.asStateFlow()

    private val speechChannel = Channel<String>(Channel.UNLIMITED)
    /** Lo que se dice en voz alta (TextToSpeech en la pantalla); en silencio no se manda nada. */
    val speech: Flow<String> = speechChannel.receiveAsFlow()

    /** Solo pruebas: lo dicho desde la última llamada. */
    internal fun drainSpeech(): List<String> = generateSequence { speechChannel.tryReceive().getOrNull() }.toList()

    private var route: NavRoute? = null
    private var lastFix: Fix? = null
    private var along: Double? = null
    private var course: Double? = null
    private var nearby: List<PublicIncident> = emptyList()
    private val spokenIncidents = HashSet<String>()
    private val seenRouteIncidents = HashSet<String>()
    private var detector = OffRouteDetector()
    private var policy = ReroutePolicy()
    private var announcements = Announcements()
    private val routeLock = Mutex()
    private var loopJob: Job? = null
    private var rerouteJob: Job? = null
    private var lastCheckAt: Long? = null
    /** La ruta actual pasa por un bloqueo de la copia (último chequeo en vivo). */
    private var blockedSeen = false

    /** S32: solo arranca con una ruta revisada ([RouteOutcome.Found.verified]). */
    fun start(destination: Place, found: RouteOutcome.Found) {
        if (!found.verified) return
        loopJob?.cancel()
        rerouteJob?.cancel()
        route = navRoute(found, LatLon(destination.lat, destination.lon))
        lastFix = null
        along = null
        course = null
        nearby = emptyList()
        spokenIncidents.clear()
        seenRouteIncidents.clear()
        blockedSeen = false
        detector = OffRouteDetector()
        policy = ReroutePolicy()
        announcements = Announcements()
        val previous = _ui.value
        _ui.value = NavUi(
            active = true,
            destination = destination,
            withoutIncidentCoverage = found.withoutIncidentCoverage,
            coverageWarning = found.coverageWarning,
            muted = previous.muted,
            camera = CameraState(previous.camera.mode),
        )
        refresh(found.geometry.firstOrNull() ?: LatLon(destination.lat, destination.lon), null)
        startLoop()
    }

    private fun startLoop() {
        loopJob?.cancel()
        loopJob = viewModelScope.launch {
            while (isActive) {
                delay(LIVE_INTERVAL_MS)
                liveCheck()
            }
        }
    }

    fun onLocation(fix: Fix) {
        val state = _ui.value
        if (!state.active || state.arrived) return
        route ?: return
        course = Course.of(fix, lastFix, course)
        lastFix = fix
        val progress = refresh(fix.point, fix.speedMps) ?: return
        if (_ui.value.arrived) return
        val accurate = fix.accuracyM == null || fix.accuracyM <= MAX_ACCURACY_M
        val off = accurate && detector.update(progress.offsetM, course?.let { Geo.turnDeg(progress.bearingDeg, it) }, fix.speedMps, fix.timeMs)
        _ui.update { it.copy(offRoute = off) }
        if (off) rerouteFromHere()
    }

    /** Chequeo en vivo ya (sin esperar los 15 s); los pedidos de ruta siguen respetando sus límites. */
    fun checkNow(): Job = viewModelScope.launch { liveCheck() }

    /** Al volver a la app o a tener red; dos avisos seguidos (los dos a la vez al abrir) hacen un solo chequeo. */
    fun onResume() {
        if (!_ui.value.active || _ui.value.arrived) return
        val last = lastCheckAt
        if (last != null && clock.millis() - last < RESUME_DEDUP_MS) return
        checkNow()
    }

    fun onNetworkAvailable() = onResume()

    fun onNetworkLost() {
        if (_ui.value.active) _ui.update { it.copy(offline = true) }
    }

    fun toggleCamera() = _ui.update { it.copy(camera = it.camera.toggled()) }

    fun onUserPan() = _ui.update { it.copy(camera = it.camera.panned()) }

    fun recenter() = _ui.update { it.copy(camera = it.camera.recentered()) }

    fun toggleMute() = _ui.update { it.copy(muted = !it.muted) }

    fun dismissNotice() = _ui.update { it.copy(notice = null) }

    /**
     * S26: un lugar guardado tocado durante el viaje pasa a ser el destino. Es un pedido de la persona: no espera los
     * 30 s entre pedidos, pero sí el tiempo de espera de un 429.
     */
    fun changeDestination(destination: Place) {
        val current = route ?: return
        if (!_ui.value.active) return
        val origin = lastFix?.point ?: along?.let(current.line::pointAt) ?: current.line.points.first()
        val target = LatLon(destination.lat, destination.lon)
        rerouteJob?.cancel()
        rerouteJob = viewModelScope.launch {
            routeLock.lock()
            try {
                val now = clock.millis()
                if (policy.blocked(now)) {
                    _ui.update { it.copy(notice = com.visordatossig.alerta.network.ApiMessages.TOO_MANY) }
                    return@launch
                }
                policy.onRequest(now)
                _ui.update { it.copy(rerouting = true) }
                when (val outcome = fetchRoute(origin, target)) {
                    is NavFetch.Found -> {
                        spokenIncidents.clear()
                        _ui.update { it.copy(destination = destination, arrived = false) }
                        switchTo(outcome.route, notice = null)
                        startLoop()
                    }
                    is NavFetch.Failed -> _ui.update { it.copy(notice = outcome.message ?: Instructions.NO_ROUTE) }
                }
            } finally {
                _ui.update { it.copy(rerouting = false) }
                routeLock.unlock()
            }
        }
    }

    fun stop() {
        loopJob?.cancel()
        rerouteJob?.cancel()
        route = null
        _ui.update { NavUi(muted = it.muted, camera = CameraState(it.camera.mode)) }
    }

    override fun onCleared() {
        speechChannel.close()
    }

    // ---------------------------------------------------------------- guía

    private fun speak(text: String) {
        if (!_ui.value.muted) speechChannel.trySend(text)
    }

    /** Recalcula el avance y los textos para [position]; null sin ruta. */
    private fun refresh(position: LatLon, speedMps: Double?): com.visordatossig.alerta.nav.Progress? {
        val r = route ?: return null
        val p = RouteProgress.of(r, position, along)
        along = p.alongM
        if (p.arrived) {
            arrive(position)
            return p
        }
        val hits = IncidentsOnRoute.match(nearby, r.line, p.alongM)
        _ui.update {
            it.copy(
                route = r.line.points,
                source = r.source,
                maneuver = p.next,
                instruction = p.next?.let(Instructions::text),
                distanceToNext = p.distanceToNextM?.let(Instructions::distance),
                thenText = p.then?.let(Instructions::then),
                remainingDistance = RouteFormat.distance(p.remainingM),
                remainingTime = RouteFormat.duration(p.remainingS),
                eta = RouteProgress.eta(clock.millis(), p.remainingS),
                street = p.street,
                incidentAlert = hits.firstOrNull()?.let { h -> Instructions.incidentBanner(h.incident.tipo, h.aheadM) },
                position = position,
                courseDeg = course,
                speedMps = speedMps,
            )
        }
        announcements.update(p.next, p.distanceToNextM, speedMps)?.let(::speak)
        return p
    }

    private fun arrive(position: LatLon) {
        loopJob?.cancel()
        rerouteJob?.cancel()
        _ui.update {
            it.copy(
                arrived = true,
                instruction = Instructions.ARRIVED,
                maneuver = null,
                distanceToNext = null,
                thenText = null,
                remainingDistance = null,
                remainingTime = null,
                incidentAlert = null,
                offRoute = false,
                rerouting = false,
                position = position,
            )
        }
        speak(Instructions.ARRIVED)
    }

    // ---------------------------------------------------------------- fuera de ruta y chequeo en vivo

    private fun rerouteFromHere() {
        if (rerouteJob?.isActive == true) return
        val now = clock.millis()
        if (!policy.canRequest(now, offRoute = true)) return
        rerouteJob = viewModelScope.launch {
            if (!routeLock.tryLock()) return@launch
            try {
                policy.onRequest(now)
                _ui.update { it.copy(rerouting = true, notice = Instructions.REROUTE) }
                speak(Instructions.REROUTE)
                val origin = lastFix?.point ?: return@launch
                when (val outcome = fetchRoute(origin)) {
                    is NavFetch.Found -> switchTo(outcome.route, notice = null)
                    is NavFetch.Failed -> _ui.update { it.copy(notice = outcome.message) }
                }
            } finally {
                _ui.update { it.copy(rerouting = false) }
                routeLock.unlock()
            }
        }
    }

    private suspend fun liveCheck() {
        val current = route ?: return
        if (!_ui.value.active || _ui.value.arrived) return
        lastCheckAt = clock.millis()
        val from = along ?: 0.0
        val origin = lastFix?.point ?: current.line.points.first()
        IncidentsOnRoute.bboxAround(current.line.slice(from), BBOX_PAD_M)?.let { box ->
            when (val r = incidents.load(box)) {
                is ApiResult.Ok -> {
                    nearby = r.data
                    _ui.update { it.copy(offline = false, incidentsNearby = r.data) }
                }
                is ApiResult.Problem -> Unit
                is ApiResult.Network -> _ui.update { it.copy(offline = true) }
            }
        }
        if (route !== current) return
        val hits = IncidentsOnRoute.match(nearby, current.line, from)
        val hasNewHit = hits.any { it.incident.id !in seenRouteIncidents }
        // S32: lo que falta de la ruta, contra los bloqueos de la copia sin conexión.
        val blocked = offline.crossesBlock(current.line.slice(from))
        val newlyBlocked = blocked && !blockedSeen
        blockedSeen = blocked
        if (route !== current) return
        val now = clock.millis()
        if (policy.canRequest(now, offRoute = hasNewHit || newlyBlocked) && routeLock.tryLock()) {
            try {
                hits.forEach { seenRouteIncidents.add(it.incident.id) }
                policy.onRequest(now)
                when (val outcome = fetchRoute(origin, preferGraph = hits.isNotEmpty() || blocked)) {
                    is NavFetch.Found -> if (route === current) {
                        val reason = RouteSwitch.decide(current.line, from, hits, outcome.route, currentBlocked = blocked)
                        if (reason != null) {
                            speak(Instructions.REROUTE_CUT)
                            switchTo(outcome.route, notice = Instructions.REROUTE_CUT)
                        } else if (current.withoutIncidentCoverage != outcome.route.withoutIncidentCoverage ||
                            current.coverageWarning != outcome.route.coverageWarning
                        ) {
                            route = current.copy(
                                withoutIncidentCoverage = outcome.route.withoutIncidentCoverage,
                                coverageWarning = outcome.route.coverageWarning,
                            )
                            _ui.update {
                                it.copy(
                                    withoutIncidentCoverage = outcome.route.withoutIncidentCoverage,
                                    coverageWarning = outcome.route.coverageWarning,
                                )
                            }
                        }
                    }
                    // Con la ruta actual bloqueada y sin ruta segura: se avisa (una vez por ruta).
                    is NavFetch.Failed -> if (newlyBlocked && outcome.noSafeRoute && route === current) {
                        _ui.update { it.copy(notice = RouteMessages.NO_SAFE_ROUTE) }
                    }
                }
            } finally {
                routeLock.unlock()
            }
        }
        announceIncidents()
    }

    /** Dice cada incidente nuevo por delante una sola vez. */
    private fun announceIncidents() {
        val r = route ?: return
        if (!_ui.value.active || _ui.value.arrived) return
        val hits: List<IncidentOnRoute> = IncidentsOnRoute.match(nearby, r.line, along ?: 0.0)
        val first = hits.firstOrNull()
        _ui.update { it.copy(incidentAlert = first?.let { h -> Instructions.incidentBanner(h.incident.tipo, h.aheadM) }) }
        hits.filter { spokenIncidents.add(it.incident.id) }.firstOrNull()?.let { h ->
            speak(Instructions.incidentBanner(h.incident.tipo, h.aheadM))
        }
    }

    private fun switchTo(next: NavRoute, notice: String?) {
        route = next
        along = null
        seenRouteIncidents.clear()
        blockedSeen = false
        detector.reset()
        announcements = Announcements()
        _ui.update {
            it.copy(
                offRoute = false,
                notice = notice,
                withoutIncidentCoverage = next.withoutIncidentCoverage,
                coverageWarning = next.coverageWarning,
            )
        }
        refresh(lastFix?.point ?: next.line.points.first(), lastFix?.speedMps)
    }

    private sealed interface NavFetch {
        data class Found(val route: NavRoute) : NavFetch
        /** [message]: lo que se muestra (null = nada que decir, por ejemplo un 429). [noSafeRoute]: S32, sin ruta segura. */
        data class Failed(val message: String?, val noSafeRoute: Boolean = false) : NavFetch
    }

    /**
     * `POST /api/rutas` desde [origin] (con maniobras); sin API, el motor del teléfono con la copia. S32: solo devuelve una
     * ruta revisada; si no se puede garantizar, ninguna ([RouteMessages.NO_SAFE_ROUTE]).
     */
    private suspend fun fetchRoute(origin: LatLon, target: LatLon? = null, preferGraph: Boolean = false): NavFetch {
        val destination = target ?: route?.destination ?: return NavFetch.Failed(null)
        val outcome = routes.route(origin, destination, steps = true, preferGraph = preferGraph)
            .withLocalSafeFallback(origin, destination, offline)
        val now = clock.millis()
        return when (outcome) {
            is RouteOutcome.Found -> {
                if (!outcome.verified) return NavFetch.Failed(RouteMessages.NO_SAFE_ROUTE, noSafeRoute = true)
                policy.onSuccess()
                _ui.update { it.copy(offline = outcome.offline != null) }
                NavFetch.Found(navRoute(outcome, destination))
            }
            is RouteOutcome.Error -> {
                if (outcome.status == 429) policy.onRateLimited(now)
                if (outcome.unreachable && outcome.status == null) _ui.update { it.copy(offline = true) }
                when {
                    outcome.status == 429 -> NavFetch.Failed(null)
                    outcome.noSafeRoute -> NavFetch.Failed(RouteMessages.NO_SAFE_ROUTE, noSafeRoute = true)
                    outcome.unreachable -> NavFetch.Failed(null)
                    else -> NavFetch.Failed(Instructions.NO_ROUTE)
                }
            }
            is RouteOutcome.NoRoute -> NavFetch.Failed(Instructions.NO_ROUTE)
            is RouteOutcome.OutsideNetwork -> NavFetch.Failed(RouteMessages.outsideNetwork(outcome.point))
        }
    }

    private fun navRoute(found: RouteOutcome.Found, destination: LatLon): NavRoute {
        val line = RouteLine(found.geometry)
        val maneuvers = found.maneuvers.ifEmpty { GeometryManeuvers.derive(line) }
        val source = if (found.maneuvers.isEmpty()) ManeuverSource.Geometry else found.maneuverSource ?: ManeuverSource.Geometry
        return NavRoute(
            line = line,
            maneuvers = maneuvers,
            durationS = found.durationS,
            motor = found.motor,
            destination = destination,
            source = source,
            osrmUnavailable = found.osrmUnavailable,
            withoutIncidentCoverage = found.withoutIncidentCoverage,
            coverageWarning = found.coverageWarning,
            verified = found.verified,
        )
    }

    companion object {
        /** Chequeo en vivo de incidentes y de la ruta de la API (15 s para reaccionar rápido a cortes nuevos). */
        const val LIVE_INTERVAL_MS = 15_000L
        /** Margen de la caja de incidentes alrededor de la ruta que falta. */
        const val BBOX_PAD_M = 100.0
        /** Dos pedidos de chequeo dentro de este tiempo (volver a la app y red recuperada) cuentan como uno. */
        const val RESUME_DEDUP_MS = 5_000L
        /** Con peor precisión no se decide fuera de ruta. */
        const val MAX_ACCURACY_M = 50.0
    }
}
