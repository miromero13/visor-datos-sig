package com.visordatossig.alerta.route

/**
 * Tarjeta de la ruta segura (S22, pantalla 04 «Ruta»): tiempo y distancia de la ruta real, qué motor la calculó y por
 * qué no hay ruta. `POST /api/rutas` no devuelve los tramos evitados (solo los recorridos), así que la tarjeta no los
 * lista ni compara con una «ruta habitual» que la API no manda.
 */
data class RouteCard(
    val kind: Kind,
    val title: String,
    val eta: String? = null,
    val distance: String? = null,
    val badge: String? = null,
    val detail: String? = null,
    val warning: String? = null,
) {
    enum class Kind { Computing, Route, NoRoute, Problem, Error }

    companion object {
        const val COMPUTING = "Calculando una ruta que evite los tramos afectados…"
        const val NO_ROUTE_DETAIL =
            "Todos los caminos al destino pasan por un tramo cortado. No dibujamos una línea recta porque no sería un camino transitable."
        const val ERROR_TITLE = "No se pudo calcular la ruta."
        const val OUTSIDE_TITLE = "Fuera de la red vial"

        fun of(computing: Boolean, outcome: RouteOutcome?, destination: String?): RouteCard? = when (outcome) {
            null -> if (computing) RouteCard(Kind.Computing, COMPUTING) else null
            // S32: una línea sin revisar nunca se muestra como ruta.
            is RouteOutcome.Found -> if (!outcome.verified) RouteCard(Kind.Error, ERROR_TITLE, detail = RouteMessages.NO_SAFE_ROUTE) else RouteCard(
                kind = Kind.Route,
                title = destination?.let { "Hasta $it" } ?: "Ruta segura",
                eta = RouteFormat.duration(outcome.durationS),
                distance = RouteFormat.distance(outcome.distanceM),
                badge = when {
                    outcome.partialCoverage -> RouteMessages.PARTIAL_COVERAGE_BADGE
                    outcome.withoutIncidentCoverage -> RouteMessages.NO_COVERAGE_BADGE
                    outcome.motor == "grafo" -> "Ruta alternativa · evita los tramos afectados"
                    // Solo una ruta de OSRM revisada contra los bloqueos (el resto nunca llega acá).
                    outcome.motor == "osrm" && outcome.verified -> "Ruta habitual · sin tramos afectados"
                    else -> null
                },
                detail = RouteFormat.motor(outcome.motor, outcome.withoutIncidentCoverage, outcome.partialCoverage),
                warning = if (outcome.withoutIncidentCoverage) {
                    outcome.coverageWarning ?: if (outcome.partialCoverage) RouteMessages.partialCoverage(null) else RouteMessages.outsideCoverage(null)
                } else null,
            )
            is RouteOutcome.NoRoute -> RouteCard(Kind.NoRoute, RouteMessages.NO_ROUTE, badge = "Sin ruta", detail = NO_ROUTE_DETAIL)
            is RouteOutcome.OutsideNetwork -> RouteCard(Kind.Problem, OUTSIDE_TITLE, detail = RouteMessages.outsideNetwork(outcome.point))
            is RouteOutcome.Error -> RouteCard(Kind.Error, ERROR_TITLE, detail = if (outcome.noSafeRoute) RouteMessages.NO_SAFE_ROUTE else outcome.message)
        }
    }
}
