package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteOutcome

/**
 * Ruta segura en el teléfono con la copia sin conexión (S32: toda cuenta con sesión, no solo el equipo). La usan
 * `withLocalSafeFallback` (API sin respuesta o línea de OSRM sin revisar) y la navegación.
 */
fun interface OfflineRouteFallback {
    /** Ruta del motor local; null si no hay copia. */
    suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome?

    /**
     * Ruta con la línea de OSRM [osrm] (sin revisar) cuando el origen o el destino quedan fuera de la red: tramo de adentro
     * con el motor local y lo de OSRM revisado contra los bloqueos guardados ([OfflineStitch]). Null si no hay copia.
     */
    suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): RouteOutcome? = null

    /** True si [line] pasa por un tramo bloqueado vigente de la copia; false sin copia. */
    suspend fun crossesBlock(line: List<LatLon>): Boolean = false
}

/** [OfflineRouteFallback] con [OfflineRouter] (alerta-core por UniFFI y la copia guardada). */
class CopyOfflineRouteFallback(private val router: OfflineRouter) : OfflineRouteFallback {
    override suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome? = outcome(router.route(origin, destination))

    override suspend fun stitch(origin: LatLon, destination: LatLon, osrm: RouteOutcome.Found): RouteOutcome? =
        outcome(router.stitch(origin, destination, osrm))

    override suspend fun crossesBlock(line: List<LatLon>): Boolean = router.crossesBlock(line)

    private fun outcome(result: OfflineRouteResult): RouteOutcome? = when (result) {
        is OfflineRouteResult.Computed -> result.outcome
        OfflineRouteResult.NoCopy -> null
        is OfflineRouteResult.Failed -> RouteOutcome.Error(result.message)
    }
}
