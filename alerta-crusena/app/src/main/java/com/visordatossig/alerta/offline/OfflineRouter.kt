package com.visordatossig.alerta.offline

import com.visordatossig.alerta.core.Algorithm
import com.visordatossig.alerta.core.Coord
import com.visordatossig.alerta.core.Graph
import com.visordatossig.alerta.core.Restriction
import com.visordatossig.alerta.core.RestrictionKind
import com.visordatossig.alerta.core.SnapOutcome
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteSegment
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.time.Clock
import com.visordatossig.alerta.core.RouteOutcome as EngineOutcome

/**
 * Opciones del cálculo: las mismas de `POST /api/rutas` (backend `RuteoEndpoints`): A* y ajuste de origen y destino a la
 * red a `Ruteo__MaxAjusteMetros` (250 m por defecto) o menos.
 */
data class OfflineRouteOptions(val maxSnapCm: UInt) {
    companion object {
        val API = OfflineRouteOptions(maxSnapCm = 25_000u)
    }
}

sealed interface OfflineRouteResult {
    /** [outcome] lleva `offline` con la hora de la copia de restricciones. */
    data class Computed(val outcome: RouteOutcome) : OfflineRouteResult
    data object NoCopy : OfflineRouteResult
    data class Failed(val message: String) : OfflineRouteResult
}

/** Ruta en el teléfono con la copia sin conexión (la usan «Ruta segura», la navegación y el modo Cuadrilla). */
interface OfflineRouter {
    suspend fun route(origin: LatLon, destination: LatLon): OfflineRouteResult

    /**
     * S32: ruta con la línea de OSRM [osrm] cuando el origen o el destino quedan fuera de la red ([OfflineStitch]): OSRM
     * solo afuera y revisada contra los bloqueos guardados, el tramo de adentro con el motor.
     */
    suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): OfflineRouteResult = OfflineRouteResult.NoCopy

    /** S32: true si [line] pasa por un tramo bloqueado vigente de la copia ([BlockCrossing]); false sin copia. */
    suspend fun crossesBlock(line: List<LatLon>): Boolean = false
}

object OfflineRouteMessages {
    const val ENGINE_FAILED =
        "No pudimos calcular la ruta con la copia sin conexión. Cuando tengas señal, tocá «Actualizar ahora» en «Copia sin conexión»."
}

/**
 * `alerta-core` por UniFFI con el grafo y las restricciones guardadas, igual que la API: todas las restricciones de la
 * copia, aplicadas según la hora del teléfono (`desde ≤ t < hasta`; bloqueo evita el tramo, penalización multiplica su
 * costo por el factor).
 */
class AlertaCoreOfflineRouter(
    private val store: OfflineCopyStore,
    private val clock: Clock,
    private val options: OfflineRouteOptions = OfflineRouteOptions.API,
    private val dispatcher: CoroutineDispatcher = Dispatchers.Default,
) : OfflineRouter {
    private val mutex = Mutex()
    /** Grafo cargado de la copia actual (se vuelve a cargar solo cuando cambia su suma). */
    private var loaded: Pair<String, Graph>? = null

    override suspend fun route(origin: LatLon, destination: LatLon): OfflineRouteResult {
        val copy = withContext(dispatcher) { store.current() } ?: return OfflineRouteResult.NoCopy
        val specs = copy.restricciones.map { it.toSpec() ?: return OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED) }
        val offline = OfflineCalculation(copy.restriccionesAl)
        val snapshot = copy.grafo.fechaInstantaneaOsm
        return mutex.withLock {
            withContext(dispatcher) {
                try {
                    val graph = graphFor(copy)
                    val t = clock.instant().epochSecond
                    graph.restrictions(specs.map(::engineRestriction), t).use { rs ->
                        val outcome = graph.routePoints(coord(origin), coord(destination), options.maxSnapCm, Algorithm.A_STAR, rs)
                        OfflineRouteResult.Computed(toOutcome(outcome, snapshot, offline))
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (_: Exception) {
                    OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)
                } catch (_: LinkageError) {
                    // APK sin libalerta_uniffi.so para esta ABI.
                    OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)
                }
            }
        }
    }

    override suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): OfflineRouteResult {
        val copy = withContext(dispatcher) { store.current() } ?: return OfflineRouteResult.NoCopy
        val specs = copy.restricciones.map { it.toSpec() ?: return OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED) }
        val t = clock.instant().epochSecond
        // Sin la geometría de algún bloqueo vigente no se puede revisar la línea de OSRM.
        val blockedLines = copy.activeBlockLines(t) ?: return OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)
        val blockedIds = specs.filter { it.bloqueo && it.desde <= t && t < it.hasta }.map { it.segmentId }.toSet()
        val offline = OfflineCalculation(copy.restriccionesAl)
        val snapshot = copy.grafo.fechaInstantaneaOsm
        return mutex.withLock {
            withContext(dispatcher) {
                try {
                    val graph = graphFor(copy)
                    graph.restrictions(specs.map(::engineRestriction), t).use { rs ->
                        val network = object : LocalNetwork {
                            fun snapped(p: LatLon): SnapOutcome.Found? = graph.snap(coord(p), options.maxSnapCm) as? SnapOutcome.Found
                            override fun inNetwork(p: LatLon) = snapped(p) != null
                            override fun freePoint(p: LatLon) = snapped(p)?.takeIf { it.snap.segmentId !in blockedIds }?.let { p }
                            override suspend fun route(from: LatLon, to: LatLon): RouteOutcome =
                                toOutcome(graph.routePoints(coord(from), coord(to), options.maxSnapCm, Algorithm.A_STAR, rs), snapshot, offline)
                        }
                        OfflineRouteResult.Computed(OfflineStitch.resolve(origin, destination, osrm, network, blockedLines, offline, snapshot))
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (_: Exception) {
                    OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)
                } catch (_: LinkageError) {
                    OfflineRouteResult.Failed(OfflineRouteMessages.ENGINE_FAILED)
                }
            }
        }
    }

    override suspend fun crossesBlock(line: List<LatLon>): Boolean {
        val copy = withContext(dispatcher) { store.current() } ?: return false
        val blocked = copy.activeBlockLines(clock.instant().epochSecond) ?: return false
        return withContext(dispatcher) { BlockCrossing.crosses(line, blocked) }
    }

    private fun graphFor(copy: OfflineCopy): Graph {
        loaded?.let { (sha, graph) -> if (sha == copy.grafo.sha256) return graph }
        loaded?.second?.close()
        loaded = null
        val graph = Graph.fromBytes(store.graphFile(copy).readBytes())
        loaded = copy.grafo.sha256 to graph
        return graph
    }

    private companion object {
        /** Como la API: `(int)Math.Round(lat * 1e7)`. */
        fun coord(p: LatLon) = Coord(Math.round(p.lat * 1e7).toInt(), Math.round(p.lon * 1e7).toInt())

        fun engineRestriction(s: RestrictionSpec) = Restriction(
            s.segmentId,
            if (s.bloqueo) RestrictionKind.Bloqueo else RestrictionKind.Penalizacion(s.factorPermille),
            s.desde,
            s.hasta,
        )

        fun latLon(c: Coord) = LatLon(c.latE7 / 1e7, c.lonE7 / 1e7)

        /** La misma respuesta que `POST /api/rutas` con motor `grafo` (`RuteoEndpoints.RutaDto`). */
        fun toOutcome(r: EngineOutcome, snapshot: String, offline: OfflineCalculation): RouteOutcome = when (r) {
            is EngineOutcome.Found -> {
                val coords = r.route.geometry.map(::latLon)
                RouteOutcome.Found(
                    geometry = if (coords.size == 1) coords + coords else coords,
                    motor = "grafo",
                    distanceM = r.route.lengthCm.toLong() / 100.0,
                    // .NET Math.Round(x, 1) (al par): por 10, rint, entre 10.
                    durationS = Math.rint(r.route.costMs.toLong() / 1000.0 * 10.0) / 10.0,
                    osmSnapshot = snapshot,
                    osrmUnavailable = false,
                    tramos = r.route.traversed.map { RouteSegment(it.segmentId, it.fromOsm, it.toOsm) },
                    offline = offline,
                )
            }
            EngineOutcome.SinRuta -> RouteOutcome.NoRoute(snapshot, false, offline)
            is EngineOutcome.OrigenFueraDeRed -> RouteOutcome.OutsideNetwork("origen", r.nearestCm?.toLong(), snapshot, false, offline)
            is EngineOutcome.DestinoFueraDeRed -> RouteOutcome.OutsideNetwork("destino", r.nearestCm?.toLong(), snapshot, false, offline)
        }
    }
}

/** Lector del motor (`Graph.fromBytes` + `info()`): rechaza un archivo que no cumple `engine/alerta-core/FORMAT.md`. */
object AlertaCoreGraphValidator : GraphValidator {
    override fun validate(file: File): GraphFileInfo =
        Graph.fromBytes(file.readBytes()).use { GraphFileInfo(formatVersion = it.info().formatVersion.toInt()) }
}
