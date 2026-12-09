package com.visordatossig.alerta.core

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.double
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import kotlinx.serialization.json.put

/*
 * Ejecución de las consultas de engine/fixtures/equivalence (V38) contra el enlace Kotlin de alerta-core.
 * Un solo código para la JVM del host (alerta-core-jvm-test) y para el dispositivo (alerta-crusena/app, androidTest):
 * cada consulta se traduce al JSON de `expected` y la prueba compara igualdad exacta.
 */

private fun JsonElement.long(): Long = jsonPrimitive.long

private fun coord(e: JsonElement): Coord =
    Coord(e.jsonObject["lat_e7"]!!.jsonPrimitive.int, e.jsonObject["lon_e7"]!!.jsonPrimitive.int)

private fun coordValue(c: Coord): JsonObject = buildJsonObject {
    put("lat_e7", c.latE7)
    put("lon_e7", c.lonE7)
}

private fun algorithm(q: JsonObject): Algorithm = when (val a = q["algorithm"]!!.jsonPrimitive.content) {
    "dijkstra" -> Algorithm.DIJKSTRA
    "astar" -> Algorithm.A_STAR
    else -> error("algoritmo desconocido $a")
}

internal fun parseRestrictions(v: JsonElement?): List<Restriction> =
    (v as? JsonArray ?: JsonArray(emptyList())).map { e ->
        val r = e.jsonObject
        val kind = when (val k = r["kind"]!!.jsonPrimitive.content) {
            "Bloqueo" -> RestrictionKind.Bloqueo
            "Penalizacion" -> RestrictionKind.Penalizacion(r["factor_permille"]!!.long().toUInt())
            else -> error("tipo desconocido $k")
        }
        Restriction(r["segment_id"]!!.long(), kind, r["desde"]!!.long(), r["hasta"]!!.long())
    }

private fun num(v: Long): JsonPrimitive = JsonPrimitive(v)

private fun num(v: ULong): JsonPrimitive = JsonPrimitive(v.toString().toBigInteger())

private fun leg(l: AccessLeg?): JsonElement = l?.let {
    buildJsonObject {
        put("segment_id", num(it.segmentId))
        put("length_cm", num(it.lengthCm.toLong()))
        put("cost_ms", num(it.costMs))
    }
} ?: JsonNull

private fun routeValue(r: RouteOutcome): JsonElement = when (r) {
    is RouteOutcome.Found -> buildJsonObject {
        put("status", "ok")
        put("nodes_osm", JsonArray(r.route.nodesOsm.map(::num)))
        put("segments", JsonArray(r.route.segments.map(::num)))
        put("start", leg(r.route.start))
        put("end", leg(r.route.end))
        put("cost_ms", num(r.route.costMs))
        put("length_cm", num(r.route.lengthCm))
        put("geometry", JsonArray(r.route.geometry.map(::coordValue)))
        put(
            "traversed",
            JsonArray(
                r.route.traversed.map { t ->
                    buildJsonObject {
                        put("segment_id", num(t.segmentId))
                        put("from_osm", num(t.fromOsm))
                        put("to_osm", num(t.toOsm))
                    }
                },
            ),
        )
    }
    RouteOutcome.SinRuta -> buildJsonObject { put("status", "SinRuta") }
    is RouteOutcome.OrigenFueraDeRed -> offNetwork("OrigenFueraDeRed", r.nearestCm)
    is RouteOutcome.DestinoFueraDeRed -> offNetwork("DestinoFueraDeRed", r.nearestCm)
}

private fun offNetwork(status: String, nearestCm: UInt?): JsonElement = buildJsonObject {
    put("status", status)
    put("nearest_cm", nearestCm?.let { num(it.toLong()) } ?: JsonNull)
}

internal fun run(g: Graph, q: JsonObject): JsonElement {
    val t = q["t"]?.long() ?: 0L
    return g.restrictions(parseRestrictions(q["restrictions"]), t).use { rs ->
        when (val kind = q["kind"]!!.jsonPrimitive.content) {
            "route_nodes" -> routeValue(g.routeNodes(q["from_osm"]!!.long(), q["to_osm"]!!.long(), algorithm(q), rs))
            "route_points" -> routeValue(
                g.routePoints(coord(q["from"]!!), coord(q["to"]!!), q["max_snap_cm"]!!.long().toUInt(), algorithm(q), rs),
            )
            "snap" -> when (val s = g.snap(coord(q["point"]!!), q["max_distance_cm"]!!.long().toUInt())) {
                is SnapOutcome.Found -> buildJsonObject {
                    put("status", "ok")
                    put("segment_id", num(s.snap.segmentId))
                    put("edge_from_osm", num(s.snap.edgeFromOsm))
                    put("edge_to_osm", num(s.snap.edgeToOsm))
                    put("offset_cm", num(s.snap.offsetCm.toLong()))
                    put("distance_cm", num(s.snap.distanceCm.toLong()))
                    put("snapped", coordValue(s.snap.snapped))
                }
                is SnapOutcome.FueraDeRed -> buildJsonObject {
                    put("status", "FueraDeRed")
                    put("nearest_cm", s.nearestCm?.let { num(it.toLong()) } ?: JsonNull)
                }
            }
            "accessibility" -> {
                require(q["resolution"]!!.jsonPrimitive.int == 9) { "solo resolución H3 9" }
                val cells = g.accessibility(
                    q["origins_osm"]!!.jsonArray.map { it.long() },
                    (q["origin_points"] as? JsonArray)?.map(::coord) ?: emptyList(),
                    (q["max_snap_cm"]?.long() ?: 0L).toUInt(),
                    9u,
                    rs,
                )
                JsonArray(
                    cells.map { c ->
                        buildJsonObject {
                            put("cell", c.cell.toString(16))
                            put("min_cost_ms", c.minCostMs?.let(::num) ?: JsonNull)
                        }
                    },
                )
            }
            "dbscan" -> JsonArray(
                dbscan(
                    q["points"]!!.jsonArray.map(::coord),
                    q["eps_m"]!!.jsonPrimitive.double,
                    q["min_points"]!!.long().toUInt(),
                ).map { l -> l?.let { num(it.toLong()) } ?: JsonNull },
            )
            else -> error("consulta desconocida $kind")
        }
    }
}
