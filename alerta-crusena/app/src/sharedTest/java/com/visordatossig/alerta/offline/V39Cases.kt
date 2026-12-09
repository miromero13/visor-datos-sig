package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.OfflineCalculation
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.route.RouteSegment
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import kotlinx.serialization.json.longOrNull
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import java.time.Instant
import java.time.ZoneOffset

/**
 * V39 (Etapa 7, D43): casos de `engine/fixtures/equivalence` que la API calcula igual que el teléfono. Son las consultas
 * `route_points` con A* (`POST /api/rutas` usa A* entre puntos). Cada `expected` es la salida de `alerta-core`, el mismo
 * motor que usa la API por alerta-ffi (equivalencia .NET 61/61); [V39Case.api] la traduce como lo hace la API
 * (`RuteoEndpoints.RutaDto`). Solo pruebas: grafos sintéticos, no datos reales. Compartido por la prueba en la JVM y la del
 * dispositivo.
 */
data class V39Case(
    val file: String,
    val id: String,
    val graphBytes: ByteArray,
    val grafo: GrafoVigente,
    val restricciones: RestriccionesVigentes,
    /** Hora de la consulta (segundos Unix): la del reloj del teléfono en la prueba. */
    val t: Long,
    val origin: LatLon,
    val destination: LatLon,
    val maxSnapCm: UInt,
    /** Lo que respondería la API con el mismo grafo y las mismas restricciones, marcado como cálculo sin conexión. */
    val api: RouteOutcome,
) {
    override fun toString(): String = "$file / $id"
    override fun equals(other: Any?): Boolean = other is V39Case && other.file == file && other.id == id
    override fun hashCode(): Int = 31 * file.hashCode() + id.hashCode()
}

object V39Cases {
    /** Hora de la copia de restricciones (`generadoEn`) que usan las pruebas. */
    const val GENERADO_EN = "2026-12-09T15:00:00+00:00"

    /** [read] lee un archivo de la carpeta de casos (archivo en la JVM, asset en el dispositivo). */
    fun load(names: List<String>, read: (String) -> ByteArray): List<V39Case> = names.filter { it.endsWith(".json") }.sorted().flatMap { name ->
        val doc = Json.parseToJsonElement(read(name).decodeToString()).jsonObject
        val graphName = doc["graph"]!!.jsonPrimitive.content
        val bytes = read(graphName)
        val grafo = grafoVigente(bytes, doc["format_version"]!!.jsonPrimitive.int)
        doc["queries"]!!.jsonArray.map { it.jsonObject }
            .filter { it["kind"]!!.jsonPrimitive.content == "route_points" && it["algorithm"]!!.jsonPrimitive.content == "astar" }
            .map { q ->
                val restricciones = RestriccionesVigentes(
                    idArchivoGrafo = grafo.idArchivoGrafo,
                    idInstantanea = grafo.idInstantanea,
                    sha256 = grafo.sha256,
                    generadoEn = GENERADO_EN,
                    restricciones = (q["restrictions"] as? JsonArray ?: JsonArray(emptyList())).map { restriccion(it.jsonObject) },
                )
                V39Case(
                    file = name,
                    id = q["id"]!!.jsonPrimitive.content,
                    graphBytes = bytes,
                    grafo = grafo,
                    restricciones = restricciones,
                    t = q["t"]?.jsonPrimitive?.long ?: 0L,
                    origin = latLon(q["from"]!!.jsonObject),
                    destination = latLon(q["to"]!!.jsonObject),
                    maxSnapCm = q["max_snap_cm"]!!.jsonPrimitive.long.toUInt(),
                    api = api(q["expected"]!!.jsonObject, grafo.fechaInstantaneaOsm),
                )
            }
    }

    fun sha256(bytes: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    /** Metadatos como los da `GET /api/grafo/vigente` (la fecha OSM sale del encabezado del archivo, FORMAT.md). */
    fun grafoVigente(bytes: ByteArray, formatVersion: Int): GrafoVigente {
        // Las pruebas de descarga usan bytes cualquiera (menos que un encabezado): fecha 0.
        val osmUnix = if (bytes.size >= 40) ByteBuffer.wrap(bytes, 32, 8).order(ByteOrder.LITTLE_ENDIAN).long else 0L
        return GrafoVigente(
            idArchivoGrafo = 7,
            idInstantanea = 3,
            versionFormato = formatVersion,
            versionMotor = "test",
            sha256 = sha256(bytes),
            tamanoBytes = bytes.size.toLong(),
            fechaInstantaneaOsm = iso(osmUnix),
            fechaGeneracion = GENERADO_EN,
        )
    }

    fun iso(epochSeconds: Long): String = Instant.ofEpochSecond(epochSeconds).atOffset(ZoneOffset.UTC).toString()

    private fun restriccion(r: JsonObject): RestriccionVigente {
        val tipo = r["kind"]!!.jsonPrimitive.content
        return RestriccionVigente(
            idTramo = r["segment_id"]!!.jsonPrimitive.long,
            tipo = tipo,
            factor = if (tipo == "Penalizacion") r["factor_permille"]!!.jsonPrimitive.long else null,
            desde = iso(r["desde"]!!.jsonPrimitive.long),
            hasta = iso(r["hasta"]!!.jsonPrimitive.long),
        )
    }

    private fun latLon(c: JsonObject) = LatLon(c["lat_e7"]!!.jsonPrimitive.int / 1e7, c["lon_e7"]!!.jsonPrimitive.int / 1e7)

    /** `RuteoEndpoints`: geometría `e7 / 1e7`, `distanciaM = length_cm / 100`, `duracionS = Math.Round(cost_ms / 1000, 1)`. */
    private fun api(expected: JsonObject, osmSnapshot: String): RouteOutcome {
        val offline = OfflineCalculation(GENERADO_EN)
        return when (val status = expected["status"]!!.jsonPrimitive.content) {
            "ok" -> {
                val coords = expected["geometry"]!!.jsonArray.map { latLon(it.jsonObject) }
                RouteOutcome.Found(
                    geometry = if (coords.size == 1) coords + coords else coords,
                    motor = "grafo",
                    distanceM = expected["length_cm"]!!.jsonPrimitive.long / 100.0,
                    // .NET Math.Round(x, 1): multiplica por 10, redondea al par y divide (Math.rint en la JVM).
                    durationS = Math.rint(expected["cost_ms"]!!.jsonPrimitive.long / 1000.0 * 10.0) / 10.0,
                    osmSnapshot = osmSnapshot,
                    osrmUnavailable = false,
                    tramos = expected["traversed"]!!.jsonArray.map { t ->
                        val o = t.jsonObject
                        RouteSegment(o["segment_id"]!!.jsonPrimitive.long, o["from_osm"]!!.jsonPrimitive.long, o["to_osm"]!!.jsonPrimitive.long)
                    },
                    offline = offline,
                )
            }
            "SinRuta" -> RouteOutcome.NoRoute(osmSnapshot, false, offline)
            "OrigenFueraDeRed", "DestinoFueraDeRed" -> RouteOutcome.OutsideNetwork(
                point = if (status == "OrigenFueraDeRed") "origen" else "destino",
                nearestCm = expected["nearest_cm"]?.jsonPrimitive?.longOrNull,
                osmSnapshot = osmSnapshot,
                osrmUnavailable = false,
                offline = offline,
            )
            else -> error("estado desconocido $status")
        }
    }
}
