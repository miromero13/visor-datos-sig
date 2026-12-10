package com.visordatossig.alerta.nav

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.OsrmRespuesta
import com.visordatossig.alerta.route.LatLon
import kotlin.math.cos

/** Solo pruebas: geometría de Santa Cruz armada en metros y respuestas reales de OSRM (src/test/resources/osrm/). */
object NavFixtures {
    const val M_PER_DEG_LAT = 111_194.93

    /** Punto a [northM] metros al norte y [eastM] al este de [p] (plano local; válido para unos km). */
    fun offset(p: LatLon, northM: Double, eastM: Double): LatLon =
        LatLon(p.lat + northM / M_PER_DEG_LAT, p.lon + eastM / (M_PER_DEG_LAT * cos(Math.toRadians(p.lat))))

    /** Esquina de la Plaza 24 de Septiembre. */
    val A = LatLon(-17.7834, -63.1821)
    /** 200 m al norte de [A]. */
    val B = offset(A, 200.0, 0.0)
    /** 200 m al este de [B]. */
    val C = offset(B, 0.0, 200.0)

    /** Ruta en L: 200 m al norte por «Calle A», giro a la derecha, 200 m al este por «Calle B». */
    val L = listOf(A, B, C)

    fun lManeuvers(line: RouteLine = RouteLine(L)) = listOf(
        Maneuver(ManeuverType.Depart, Direction.Straight, A, "Calle A", 0.0),
        Maneuver(ManeuverType.Turn, Direction.Right, B, "Calle B", 200.0),
        Maneuver(ManeuverType.Arrive, null, C, "Calle B", line.lengthM),
    )

    fun osrm(name: String): OsrmRespuesta = ApiJson.decodeFromString(OsrmRespuesta.serializer(), osrmText(name))

    fun osrmText(name: String): String =
        requireNotNull(NavFixtures::class.java.getResource("/osrm/$name.json")) { "falta osrm/$name.json" }.readText()
}
