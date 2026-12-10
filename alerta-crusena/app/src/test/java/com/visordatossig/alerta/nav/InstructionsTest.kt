package com.visordatossig.alerta.nav

import com.visordatossig.alerta.nav.NavFixtures.A
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** S26: tipos y modificadores de OSRM a indicaciones en voseo. */
class InstructionsTest {
    private fun m(type: ManeuverType, dir: Direction?, street: String? = null, exit: Int? = null) = Maneuver(type, dir, A, street, 0.0, exit)

    @Test
    fun osrmTypesAndModifiersAreMapped() {
        assertEquals(ManeuverType.Turn, ManeuverMapping.type("turn"))
        assertEquals(ManeuverType.NewName, ManeuverMapping.type("new name"))
        assertEquals(ManeuverType.Depart, ManeuverMapping.type("depart"))
        assertEquals(ManeuverType.Arrive, ManeuverMapping.type("arrive"))
        assertEquals(ManeuverType.Merge, ManeuverMapping.type("merge"))
        assertEquals(ManeuverType.OnRamp, ManeuverMapping.type("on ramp"))
        assertEquals(ManeuverType.OffRamp, ManeuverMapping.type("off ramp"))
        assertEquals(ManeuverType.Fork, ManeuverMapping.type("fork"))
        assertEquals(ManeuverType.EndOfRoad, ManeuverMapping.type("end of road"))
        assertEquals(ManeuverType.Continue, ManeuverMapping.type("continue"))
        assertEquals(ManeuverType.Continue, ManeuverMapping.type("use lane"))
        assertEquals(ManeuverType.Roundabout, ManeuverMapping.type("roundabout"))
        assertEquals(ManeuverType.Roundabout, ManeuverMapping.type("rotary"))
        assertEquals(ManeuverType.Turn, ManeuverMapping.type("roundabout turn"))
        assertEquals(ManeuverType.ExitRoundabout, ManeuverMapping.type("exit roundabout"))
        assertEquals(ManeuverType.ExitRoundabout, ManeuverMapping.type("exit rotary"))
        assertEquals(ManeuverType.Notification, ManeuverMapping.type("notification"))
        // Un tipo nuevo de OSRM se trata como un giro (el modificador dice hacia dónde).
        assertEquals(ManeuverType.Turn, ManeuverMapping.type("algo nuevo"))

        assertEquals(Direction.Straight, ManeuverMapping.direction("straight"))
        assertEquals(Direction.SlightLeft, ManeuverMapping.direction("slight left"))
        assertEquals(Direction.Left, ManeuverMapping.direction("left"))
        assertEquals(Direction.SharpLeft, ManeuverMapping.direction("sharp left"))
        assertEquals(Direction.SlightRight, ManeuverMapping.direction("slight right"))
        assertEquals(Direction.Right, ManeuverMapping.direction("right"))
        assertEquals(Direction.SharpRight, ManeuverMapping.direction("sharp right"))
        assertEquals(Direction.UTurn, ManeuverMapping.direction("uturn"))
        assertNull(ManeuverMapping.direction(null))
        assertNull(ManeuverMapping.direction("raro"))
    }

    @Test
    fun turnTextsInVoseo() {
        assertEquals("Girá a la derecha por Av. Cañoto", Instructions.text(m(ManeuverType.Turn, Direction.Right, "Av. Cañoto")))
        assertEquals("Girá a la izquierda", Instructions.text(m(ManeuverType.Turn, Direction.Left)))
        assertEquals("Girá levemente a la izquierda por Calle Don Bosco", Instructions.text(m(ManeuverType.Turn, Direction.SlightLeft, "Calle Don Bosco")))
        assertEquals("Girá levemente a la derecha", Instructions.text(m(ManeuverType.Turn, Direction.SlightRight, " ")))
        assertEquals("Girá cerrado a la izquierda", Instructions.text(m(ManeuverType.Turn, Direction.SharpLeft)))
        assertEquals("Girá cerrado a la derecha", Instructions.text(m(ManeuverType.Turn, Direction.SharpRight)))
        assertEquals("Hacé un giro en U", Instructions.text(m(ManeuverType.Turn, Direction.UTurn)))
        assertEquals("Seguí derecho por Calle Sucre", Instructions.text(m(ManeuverType.Turn, Direction.Straight, "Calle Sucre")))
        assertEquals("Seguí por Calle Cochabamba", Instructions.text(m(ManeuverType.NewName, Direction.Straight, "Calle Cochabamba")))
        assertEquals("Seguí derecho", Instructions.text(m(ManeuverType.NewName, Direction.Straight)))
        assertEquals("Seguí derecho por Avenida Banzer", Instructions.text(m(ManeuverType.Continue, Direction.Straight, "Avenida Banzer")))
        assertEquals("Girá a la izquierda por Avenida Banzer", Instructions.text(m(ManeuverType.Continue, Direction.Left, "Avenida Banzer")))
        assertEquals("Al final de la calle, girá a la derecha por Calle Ayacucho", Instructions.text(m(ManeuverType.EndOfRoad, Direction.Right, "Calle Ayacucho")))
        assertEquals("En la bifurcación, mantenete a la izquierda", Instructions.text(m(ManeuverType.Fork, Direction.SlightLeft, "")))
        assertEquals("En la bifurcación, mantenete a la derecha por Avenida San Aurelio", Instructions.text(m(ManeuverType.Fork, Direction.SlightRight, "Avenida San Aurelio")))
        assertEquals("Incorporate a Avenida Cristo Redentor", Instructions.text(m(ManeuverType.Merge, Direction.SlightLeft, "Avenida Cristo Redentor")))
        assertEquals("Incorporate a la vía", Instructions.text(m(ManeuverType.Merge, Direction.SlightRight)))
        assertEquals("Tomá la rampa a la derecha hacia Doble Vía La Guardia", Instructions.text(m(ManeuverType.OnRamp, Direction.Right, "Doble Vía La Guardia")))
        assertEquals("Tomá la salida a la izquierda", Instructions.text(m(ManeuverType.OffRamp, Direction.SlightLeft)))
        assertEquals("Arrancá por Calle 24 de Septiembre", Instructions.text(m(ManeuverType.Depart, Direction.Left, "Calle 24 de Septiembre")))
        assertEquals("Arrancá", Instructions.text(m(ManeuverType.Depart, null)))
        assertEquals("Llegás a tu destino a la izquierda", Instructions.text(m(ManeuverType.Arrive, Direction.Left)))
        assertEquals("Llegás a tu destino", Instructions.text(m(ManeuverType.Arrive, Direction.Straight)))
        assertEquals("Llegás a tu destino", Instructions.text(m(ManeuverType.Arrive, null)))
    }

    @Test
    fun roundaboutsNameTheExitInWords() {
        assertEquals("En la rotonda, tomá la segunda salida hacia Avenida San Aurelio", Instructions.text(m(ManeuverType.Roundabout, Direction.Straight, "Avenida San Aurelio", 2)))
        assertEquals("En la rotonda, tomá la primera salida", Instructions.text(m(ManeuverType.Roundabout, Direction.Right, null, 1)))
        assertEquals("En la rotonda, tomá la octava salida", Instructions.text(m(ManeuverType.Roundabout, Direction.Left, null, 8)))
        assertEquals("En la rotonda, tomá la salida 9", Instructions.text(m(ManeuverType.Roundabout, Direction.Left, null, 9)))
        assertEquals("Entrá a la rotonda", Instructions.text(m(ManeuverType.Roundabout, Direction.Left, null, null)))
    }

    @Test
    fun cuesCarryTheRoundedDistance() {
        val right = m(ManeuverType.Turn, Direction.Right, "Av. Cañoto")
        assertEquals("En 200 m, girá a la derecha por Av. Cañoto", Instructions.cue(200.0, right))
        assertEquals("En 200 m, girá a la derecha por Av. Cañoto", Instructions.cue(183.0, right))
        assertEquals("En 150 m, girá a la derecha por Av. Cañoto", Instructions.cue(160.0, right))
        assertEquals("En 70 m, girá a la derecha por Av. Cañoto", Instructions.cue(68.0, right))
        assertEquals("En 1,2 km, girá a la derecha por Av. Cañoto", Instructions.cue(1_240.0, right))
        assertEquals("En 2 km, girá a la derecha por Av. Cañoto", Instructions.cue(1_960.0, right))
        assertEquals("En 200 metros, girá a la derecha por Av. Cañoto", Instructions.spokenCue(190.0, right))
        assertEquals("En 1 kilómetro, girá a la derecha por Av. Cañoto", Instructions.spokenCue(1_010.0, right))
        assertEquals("En 1,5 kilómetros, girá a la derecha por Av. Cañoto", Instructions.spokenCue(1_480.0, right))
        assertEquals("Girá a la derecha por Av. Cañoto", Instructions.spokenText(right))
        // La rotonda se dice con la salida en palabras.
        assertEquals("En 300 metros, en la rotonda, tomá la segunda salida", Instructions.spokenCue(300.0, m(ManeuverType.Roundabout, Direction.Straight, null, 2)))
        assertEquals("En 80 m, llegás a tu destino a la derecha", Instructions.cue(80.0, m(ManeuverType.Arrive, Direction.Right)))
        assertEquals("10 m", Instructions.distance(3.0))
        assertEquals("850 m", Instructions.distance(849.0))
        assertEquals("1 km", Instructions.distance(990.0))
    }

    @Test
    fun liveSafetyTexts() {
        assertEquals("Incidente confirmado en tu ruta: Calle anegada, a 350 m", Instructions.incidentBanner("Calle anegada", 352.0))
        assertEquals("Incidente confirmado en tu ruta, a 1,2 km", Instructions.incidentBanner(null, 1_190.0))
        assertEquals("Incidente confirmado en tu ruta: Árbol caído, a 10 m", Instructions.incidentBanner("Árbol caído", 0.0))
        assertEquals("Recalculando: hay un corte confirmado en tu ruta", Instructions.REROUTE_CUT)
        assertEquals("Llegaste a destino", Instructions.ARRIVED)
        assertEquals("Sin conexión: sin datos en vivo", Instructions.OFFLINE)
    }
}
