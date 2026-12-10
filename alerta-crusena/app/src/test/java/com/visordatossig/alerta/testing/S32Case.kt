package com.visordatossig.alerta.testing

import com.visordatossig.alerta.nav.NavFixtures
import com.visordatossig.alerta.nav.RouteLine
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteRepositoryTest
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/**
 * Solo pruebas: el caso de producción de S32. Origen fuera de la red (-17.875633, -63.163750), destino adentro
 * (-17.757388, -63.199494); la línea real de OSRM (`src/test/resources/osrm/s32_caso_usuario.json`) entra a la cobertura y
 * pasa a 7,9 m de una «Calle bloqueada» validada (Bloqueo) en (-17.7966549, -63.2160471).
 */
object S32Case {
    val origin = LatLon(-17.875633, -63.163750)
    val destination = LatLon(-17.757388, -63.199494)
    val block = LatLon(-17.7966549, -63.2160471)

    /** La red de la copia en las pruebas: todo lo que queda al norte de -17.84 (el origen queda afuera). */
    const val NETWORK_SOUTH_LAT = -17.84

    val osrm: List<LatLon> by lazy {
        val text = requireNotNull(S32Case::class.java.getResource("/osrm/s32_caso_usuario.json")) { "falta osrm/s32_caso_usuario.json" }.readText()
        val route = ApiJson.parseToJsonElement(text).jsonObject["routes"]!!.jsonArray.first().jsonObject
        (route["geometry"]!!.jsonObject["coordinates"] as JsonArray).map {
            val c = it.jsonArray
            LatLon(c[1].jsonPrimitive.double, c[0].jsonPrimitive.double)
        }
    }

    /** El tramo bloqueado: 80 m que corren junto a la línea de OSRM alrededor de [block], 7,9 m al oeste de ella. */
    val blockedTramo: List<LatLon> by lazy {
        val line = RouteLine(osrm)
        val along = line.snap(block).alongM
        (-40..40 step 10).map { d -> NavFixtures.offset(line.pointAt(along + d), 0.0, -7.9) }
    }

    /** Respuesta de OSRM (`polyline6`, como la pide la app). */
    fun osrmResponse(): String =
        """{"code":"Ok","routes":[{"geometry":${kotlinx.serialization.json.JsonPrimitive(RouteRepositoryTest.encode(osrm))},"distance":17268.6,"duration":1071.0}],"waypoints":[]}"""
}
