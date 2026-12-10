package com.visordatossig.alerta.nav

import com.visordatossig.alerta.nav.NavFixtures.A
import com.visordatossig.alerta.nav.NavFixtures.B
import com.visordatossig.alerta.nav.NavFixtures.C
import com.visordatossig.alerta.nav.NavFixtures.L
import com.visordatossig.alerta.nav.NavFixtures.offset
import com.visordatossig.alerta.network.OsrmLeg
import com.visordatossig.alerta.network.OsrmManeuver
import com.visordatossig.alerta.network.OsrmRuta
import com.visordatossig.alerta.network.OsrmStep
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Polyline
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S26: maniobras de OSRM (`steps=true`, respuestas reales de maps.devhooh.com guardadas en src/test/resources/osrm/),
 * puntos de paso sobre la geometría de la API y giros sacados de la geometría cuando OSRM no sirve.
 */
class ManeuverSourcesTest {

    private fun lineOf(route: OsrmRuta) = RouteLine(Polyline.decode(route.geometry!!, 6))

    @Test
    fun realOsrmStepsBecomeManeuversAlongTheLine() {
        val route = NavFixtures.osrm("centro_a_sur").routes.first()
        val line = lineOf(route)

        val maneuvers = OsrmManeuvers.from(route, line)!!

        assertEquals(20, maneuvers.size)
        assertEquals(ManeuverType.Depart, maneuvers.first().type)
        assertEquals(0.0, maneuvers.first().alongM, 1.0)
        assertEquals(ManeuverType.Arrive, maneuvers.last().type)
        assertEquals(line.lengthM, maneuvers.last().alongM, 2.0)
        assertEquals(maneuvers.map { it.alongM }.sorted(), maneuvers.map { it.alongM })

        val arenales = maneuvers[1]
        assertEquals(ManeuverType.Turn, arenales.type)
        assertEquals(Direction.Right, arenales.direction)
        assertEquals("Calle Arenales", arenales.street)
        // El paso de salida mide 181 m en la respuesta.
        assertEquals(181.0, arenales.alongM, 5.0)
        assertEquals("Girá a la derecha por Calle Arenales", Instructions.text(arenales))

        assertEquals("Seguí por Calle Cochabamba", Instructions.text(maneuvers[3]))
        assertEquals("En la bifurcación, mantenete a la izquierda", Instructions.text(maneuvers[6]))
        val rotonda = maneuvers[11]
        assertEquals(ManeuverType.Roundabout, rotonda.type)
        assertEquals(2, rotonda.exit)
        assertEquals("En la rotonda, tomá la segunda salida hacia Avenida San Aurelio", Instructions.text(rotonda))
        assertEquals(ManeuverType.ExitRoundabout, maneuvers[12].type)
        assertEquals("Girá a la izquierda por VIRGEN DEL ROSARIO", Instructions.text(maneuvers[18]))
        // La suma de los pasos coincide con la distancia de la ruta (9 860 m).
        assertEquals(9_860.1, line.lengthM, 30.0)
    }

    @Test
    fun aRouteWithViaPointsKeepsASingleLegOfManeuvers() {
        val route = NavFixtures.osrm("via_waypoints").routes.first()
        val maneuvers = OsrmManeuvers.from(route, lineOf(route))!!
        assertEquals(15, maneuvers.size)
        assertEquals(1, maneuvers.count { it.type == ManeuverType.Depart })
        assertEquals(1, maneuvers.count { it.type == ManeuverType.Arrive })
        assertEquals("Girá a la izquierda por Avenida Argomosa", Instructions.text(maneuvers[2]))
    }

    @Test
    fun intermediateArrivalsAndDeparturesOfLegsAreDropped() {
        fun step(type: String, p: LatLon, name: String, modifier: String? = null) =
            OsrmStep(name = name, maneuver = OsrmManeuver(type, modifier, listOf(p.lon, p.lat)))
        val route = OsrmRuta(
            legs = listOf(
                OsrmLeg(listOf(step("depart", A, "Calle A"), step("arrive", offset(A, 100.0, 0.0), "Calle A"))),
                OsrmLeg(listOf(step("depart", offset(A, 100.0, 0.0), "Calle A"), step("turn", B, "Calle B", "right"), step("arrive", C, "Calle B"))),
            )
        )
        val maneuvers = OsrmManeuvers.from(route, RouteLine(L))!!
        assertEquals(listOf(ManeuverType.Depart, ManeuverType.Turn, ManeuverType.Arrive), maneuvers.map { it.type })
        assertEquals(200.0, maneuvers[1].alongM, 0.5)
    }

    @Test
    fun stepsThatDoNotFitTheLineAreRejected() {
        val route = NavFixtures.osrm("centro_a_sur").routes.first()
        // La misma respuesta contra otra línea (la L, a kilómetros): no sirve.
        assertNull(OsrmManeuvers.from(route, RouteLine(listOf(offset(A, 5_000.0, 0.0), offset(A, 5_000.0, 400.0)))))
        assertNull(OsrmManeuvers.from(OsrmRuta(), RouteLine(L)))
    }

    @Test
    fun geometryTurnsNeedMoreThan35Degrees() {
        val right = GeometryManeuvers.derive(RouteLine(L))
        assertEquals(listOf(ManeuverType.Depart, ManeuverType.Turn, ManeuverType.Arrive), right.map { it.type })
        assertEquals(Direction.Right, right[1].direction)
        assertEquals(200.0, right[1].alongM, 5.0)
        assertNull(right[1].street)
        assertEquals("En 150 m, girá a la derecha", Instructions.cue(150.0, right[1]))

        val left = GeometryManeuvers.derive(RouteLine(listOf(A, B, offset(B, 0.0, -200.0))))
        assertEquals(Direction.Left, left[1].direction)

        // 20°: una curva, no un giro.
        val bend = GeometryManeuvers.derive(RouteLine(listOf(A, B, offset(B, 188.0, 68.4))))
        assertEquals(listOf(ManeuverType.Depart, ManeuverType.Arrive), bend.map { it.type })
        // 40°: giro leve.
        val slight = GeometryManeuvers.derive(RouteLine(listOf(A, B, offset(B, 153.2, 128.6))))
        assertEquals(Direction.SlightRight, slight[1].direction)
        // 150°: giro cerrado.
        val sharp = GeometryManeuvers.derive(RouteLine(listOf(A, B, offset(B, -173.2, -100.0))))
        assertEquals(Direction.SharpLeft, sharp[1].direction)
    }

    @Test
    fun aTurnDrawnWithManyShortSegmentsCountsOnce() {
        // Esquina redondeada con 5 vértices a menos de 10 m: un solo giro a la derecha.
        val corner = listOf(
            A, offset(A, 195.0, 0.0), offset(A, 198.5, 0.5), offset(A, 200.0, 2.0), offset(A, 200.0, 5.0), offset(A, 200.0, 200.0),
        )
        val turns = GeometryManeuvers.derive(RouteLine(corner)).filter { it.type == ManeuverType.Turn }
        assertEquals(1, turns.size)
        assertEquals(Direction.Right, turns[0].direction)
    }

    @Test
    fun geometryTurnsOnARealGeometryMatchOsrm() {
        val route = NavFixtures.osrm("centro_a_sur").routes.first()
        val line = lineOf(route)
        val derived = GeometryManeuvers.derive(line)
        val osrm = OsrmManeuvers.from(route, line)!!
        // Cada giro a la derecha o a la izquierda de OSRM tiene un giro derivado a menos de 30 m.
        osrm.filter { it.type == ManeuverType.Turn && (it.direction == Direction.Right || it.direction == Direction.Left) }.forEach { o ->
            val near = derived.filter { it.type == ManeuverType.Turn }.minByOrNull { Geo.distanceM(it.location, o.location) }
            assertNotNull(near)
            assertTrue("giro en ${o.street}: ${Geo.distanceM(near!!.location, o.location)} m", Geo.distanceM(near.location, o.location) < 30.0)
            // Mismo lado; OSRM llama «derecha» a giros de 46° que por la geometría sola son leves.
            fun side(d: Direction?) = d?.name?.contains("Right")
            assertEquals(side(o.direction), side(near.direction))
        }
    }

    @Test
    fun viaPointsAreSampledEvenlyAndCapped() {
        val pts = ViaPoints.sample(RouteLine(L), maxVia = 20, minSpacingM = 100.0)
        assertEquals(5, pts.size)
        assertEquals(A, pts.first())
        assertEquals(C, pts.last())
        assertEquals(0.0, Geo.distanceM(pts[2], B), 0.5)

        val long = RouteLine(listOf(A, offset(A, 10_000.0, 0.0)))
        val capped = ViaPoints.sample(long, maxVia = 20, minSpacingM = 300.0)
        assertEquals(22, capped.size)
        assertEquals(10_000.0 / 21, Geo.distanceM(capped[0], capped[1]), 1.0)

        assertEquals(2, ViaPoints.sample(RouteLine(listOf(A, offset(A, 50.0, 0.0)))).size)
    }
}
