package com.visordatossig.alerta.route

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test

/**
 * Tarjeta de ruta del radar (S22, pantalla 04): tiempo y distancia de la ruta real, qué motor la calculó y «Sin ruta» sin
 * líneas rectas. La API no devuelve la lista de tramos evitados, así que la tarjeta no la inventa.
 */
class RouteCardTest {

    private val linea = listOf(LatLon(-17.78, -63.18), LatLon(-17.80, -63.20))

    @Test
    fun nothingToShowWithoutAComputationOrAResult() {
        assertNull(RouteCard.of(computing = false, outcome = null, destination = "Casa"))
    }

    @Test
    fun computingSaysWhatItIsDoing() {
        val card = RouteCard.of(computing = true, outcome = null, destination = "Casa")!!
        assertEquals(RouteCard.Kind.Computing, card.kind)
        assertEquals("Calculando una ruta que evite los tramos afectados…", card.title)
    }

    @Test
    fun aGraphRouteShowsTimeDistanceAndThatItAvoidsTheAffectedSegments() {
        val found = RouteOutcome.Found(linea, "grafo", 10_120.0, 1_430.0, null, false)

        val card = RouteCard.of(false, found, "Hospital Japonés")!!

        assertEquals(RouteCard.Kind.Route, card.kind)
        assertEquals("Hasta Hospital Japonés", card.title)
        assertEquals("24 min", card.eta)
        assertEquals("10,1 km", card.distance)
        assertEquals("Ruta alternativa · evita los tramos afectados", card.badge)
        assertEquals(RouteFormat.motor("grafo"), card.detail)
    }

    @Test
    fun anOsrmRouteIsTheUsualRoute() {
        val card = RouteCard.of(false, RouteOutcome.Found(linea, "osrm", 850.0, 20.0, null, false), null)!!
        assertEquals("Ruta segura", card.title)
        assertEquals("1 min", card.eta)
        assertEquals("850 m", card.distance)
        assertEquals("Ruta habitual · sin tramos afectados", card.badge)
    }

    /** S32: «sin tramos afectados» solo para una ruta revisada; una línea sin revisar no se muestra como ruta. */
    @Test
    fun theUsualRouteLabelIsOnlyForACheckedRoute() {
        val card = RouteCard.of(false, RouteOutcome.Found(linea, "osrm", 850.0, 20.0, null, false, verified = false), "Casa")!!
        assertEquals(RouteCard.Kind.Error, card.kind)
        assertNull(card.badge)
        assertNull(card.eta)
        assertEquals(RouteMessages.NO_SAFE_ROUTE, card.detail)
    }

    @Test
    fun missingFiguresStayEmpty() {
        val card = RouteCard.of(false, RouteOutcome.Found(linea, "grafo", null, null, null, false), "Casa")!!
        assertNull(card.eta)
        assertNull(card.distance)
    }

    @Test
    fun noRouteExplainsWhyAndDrawsNothing() {
        val card = RouteCard.of(false, RouteOutcome.NoRoute(null, false), "Casa")!!
        assertEquals(RouteCard.Kind.NoRoute, card.kind)
        assertEquals("Sin ruta", card.badge)
        assertEquals(RouteMessages.NO_ROUTE, card.title)
        assertEquals(
            "Todos los caminos al destino pasan por un tramo cortado. No dibujamos una línea recta porque no sería un camino transitable.",
            card.detail,
        )
        assertNull(card.eta)
    }

    @Test
    fun outsideTheNetworkAndErrorsUseTheExistingMessages() {
        val fuera = RouteCard.of(false, RouteOutcome.OutsideNetwork("destino", 9_000, null, false), "Casa")!!
        assertEquals(RouteCard.Kind.Problem, fuera.kind)
        assertEquals(RouteMessages.outsideNetwork("destino"), fuera.detail)

        val error = RouteCard.of(false, RouteOutcome.Error("Sin señal"), "Casa")!!
        assertEquals(RouteCard.Kind.Error, error.kind)
        assertEquals("No se pudo calcular la ruta.", error.title)
        assertEquals("Sin señal", error.detail)
    }

    @Test
    fun aRouteWithoutIncidentCoverageShowsCoverageBadgeAndWarning() {
        val found = RouteOutcome.Found(
            linea,
            "osrm",
            12_500.0,
            900.0,
            null,
            false,
            withoutIncidentCoverage = true,
            coverageWarning = RouteMessages.outsideCoverage("destino"),
        )

        val card = RouteCard.of(false, found, "Warnes")!!

        assertEquals(RouteCard.Kind.Route, card.kind)
        assertEquals("Hasta Warnes", card.title)
        assertEquals(RouteMessages.NO_COVERAGE_BADGE, card.badge)
        assertEquals(RouteMessages.outsideCoverage("destino"), card.warning)
        assertEquals("15 min", card.eta)
        assertFalse(card.detail.orEmpty().contains("no pasa por ningún tramo afectado", ignoreCase = true))
        assertEquals("Ruta calculada por OSRM (sin verificación de incidentes).", card.detail)
        assertFalse(RouteFormat.motor("osrm", withoutIncidentCoverage = true).contains("no pasa por ningún tramo afectado", ignoreCase = true))
    }
}
