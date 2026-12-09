package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.session.SessionStore

/** Ruta segura cuando la API no responde: el teléfono calcula con la copia sin conexión, solo para el equipo. */
fun interface OfflineRouteFallback {
    /** null si la cuenta no es del equipo (la ciudadanía sigue con el comportamiento en línea). */
    suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome?
}

class TeamOfflineRouteFallback(private val session: SessionStore, private val router: OfflineRouter) : OfflineRouteFallback {
    override suspend fun route(origin: LatLon, destination: LatLon): RouteOutcome? {
        val roles = session.current()?.cuenta?.roles ?: return null
        if (!hasTeamRole(roles)) return null
        return when (val result = router.route(origin, destination)) {
            is OfflineRouteResult.Computed -> result.outcome
            OfflineRouteResult.NoCopy -> RouteOutcome.Error(OfflineCopyMessages.NO_COPY)
            is OfflineRouteResult.Failed -> RouteOutcome.Error(result.message)
        }
    }
}
