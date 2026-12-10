package com.visordatossig.alerta.map

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject

/**
 * Ajuste del mapa base oscuro (S35, T76): el mismo de la Sala de la web (`ajustarEstiloOscuroSala`,
 * `frontend/src/Infrastructure/Maps/salaEstiloOscuro.ts`), hecho en el teléfono sobre el `dark.json` de maps.devhooh.com
 * (que no se modifica, D11). Destaca avenidas, anillos y autopistas y aclara los nombres de barrios. Puro e idempotente:
 * si no hay nada que cambiar devuelve la misma instancia.
 */
object EstiloOscuroSala {

    private data class AjusteVia(val color: String, val zoom: Double, val grosorMinimo: Double)

    // En dark.json las avenidas y anillos no tienen capas propias: transportation agrupa primary/secondary/tertiary/trunk
    // en «major», y motorway por separado.
    private val VIAS = mapOf(
        "highway_major_casing" to AjusteVia("#343d4a", 10.0, 4.0),
        "highway_major_inner" to AjusteVia("#596677", 10.0, 2.8),
        "highway_major_subtle" to AjusteVia("#3e4957", 8.0, 2.3),
        "highway_motorway_casing" to AjusteVia("#394653", 6.0, 4.2),
        "highway_motorway_inner" to AjusteVia("#69798c", 6.0, 2.3),
        "highway_motorway_subtle" to AjusteVia("#465363", 6.0, 1.6),
    )
    private const val COLOR_BARRIO = "#e5edf7"

    /** Texto JSON de entrada y de salida; lanza si el texto no es un objeto JSON. */
    fun ajustarJson(json: String): String = ajustar(Json.parseToJsonElement(json).jsonObject).toString()

    fun ajustar(estilo: JsonObject): JsonObject {
        if (texto(estilo["id"]) != "dark") return estilo
        val base = estilo["sources"] as? JsonObject
        if (texto((base?.get("openmaptiles") as? JsonObject)?.get("type")) != "vector") return estilo
        val capas = estilo["layers"] as? JsonArray ?: return estilo
        val ajustadas = capas.map { (it as? JsonObject)?.let(::ajustarCapa) ?: it }
        if (ajustadas.indices.none { ajustadas[it] !== capas[it] }) return estilo
        return con(estilo, "layers", JsonArray(ajustadas))
    }

    private fun ajustarCapa(capa: JsonObject): JsonObject {
        if (texto(capa["source"]) != "openmaptiles") return capa
        val pintura = capa["paint"] as? JsonObject ?: return capa
        val tipo = texto(capa["type"])
        val capaFuente = texto(capa["source-layer"])
        val id = texto(capa["id"])

        if (tipo == "line" && capaFuente == "transportation") {
            val ajuste = VIAS[id] ?: return capa
            val anchoOriginal = pintura["line-width"]
            val colorOriginal = pintura["line-color"]
            val ancho = ajustarParadaZoom(anchoOriginal, ajuste.zoom) { valor ->
                val n = (valor as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
                if (n != null && n > 0 && n < ajuste.grosorMinimo) numero(ajuste.grosorMinimo) else valor
            }
            val color = when {
                colorOriginal is JsonPrimitive && colorOriginal.isString ->
                    if (colorOriginal.content == ajuste.color) colorOriginal else JsonPrimitive(ajuste.color)
                id == "highway_motorway_inner" -> ajustarParadaZoom(colorOriginal, ajuste.zoom) { valor ->
                    if (valor is JsonPrimitive && valor.isString && valor.content == ajuste.color) valor else JsonPrimitive(ajuste.color)
                }
                else -> colorOriginal
            }
            if (ancho === anchoOriginal && color === colorOriginal) return capa
            val nueva = pintura.toMutableMap()
            ancho?.let { nueva["line-width"] = it }
            color?.let { nueva["line-color"] = it }
            return con(capa, "paint", JsonObject(nueva))
        }

        if (tipo != "symbol" || capaFuente != "place") return capa
        val color = pintura["text-color"] as? JsonPrimitive ?: return capa
        if (!color.isString) return capa
        if (id == "place_suburb" && color.content != COLOR_BARRIO) {
            return con(capa, "paint", con(pintura, "text-color", JsonPrimitive(COLOR_BARRIO)))
        }
        if (id == "place_other") {
            // place_other también dibuja hamlet e isolated_dwelling: conservar su color original.
            val expresion = JsonArray(
                listOf(
                    JsonPrimitive("match"),
                    JsonArray(listOf(JsonPrimitive("get"), JsonPrimitive("class"))),
                    JsonPrimitive("neighbourhood"),
                    JsonPrimitive(COLOR_BARRIO),
                    color,
                )
            )
            return con(capa, "paint", con(pintura, "text-color", expresion))
        }
        return capa
    }

    /**
     * Conserva la función de cámara legada, su base y sus demás stops. No reinterpreta expresiones ni funciones por
     * atributo que pueda traer una revisión futura del estilo.
     */
    private fun ajustarParadaZoom(valor: JsonElement?, zoom: Double, ajustar: (JsonElement) -> JsonElement): JsonElement? {
        if (valor !is JsonObject || "property" in valor) return valor
        val stops = valor["stops"] as? JsonArray ?: return valor
        val i = stops.indexOfFirst { parada ->
            val z = ((parada as? JsonArray)?.getOrNull(0) as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
            z == zoom && (parada as JsonArray).size >= 2
        }
        if (i == -1) return valor
        val parada = stops[i] as JsonArray
        val actual = parada[1]
        val resultado = ajustar(actual)
        if (resultado === actual) return valor
        val nuevos = stops.toMutableList()
        nuevos[i] = JsonArray(listOf(parada[0], resultado))
        return con(valor, "stops", JsonArray(nuevos))
    }

    private fun texto(valor: JsonElement?): String? = (valor as? JsonPrimitive)?.takeIf { it.isString }?.content

    /** Enteros sin «.0», como los escribe la plantilla del servidor. */
    private fun numero(valor: Double): JsonPrimitive =
        if (valor % 1.0 == 0.0) JsonPrimitive(valor.toLong()) else JsonPrimitive(valor)

    /** Reemplaza una clave conservando su posición. */
    private fun con(objeto: JsonObject, clave: String, valor: JsonElement): JsonObject =
        JsonObject(objeto.toMutableMap().apply { put(clave, valor) })
}
