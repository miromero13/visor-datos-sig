package com.visordatossig.alerta.map

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Test

/**
 * S35 (T76): el mismo ajuste del mapa oscuro de la Sala que la web (`frontend/src/Infrastructure/Maps/salaEstiloOscuro.ts`
 * y su prueba). Las plantillas son copias de `map-server/styles/` en `src/test/resources/map-styles/`.
 */
class EstiloOscuroSalaTest {

    private fun plantilla(nombre: String): String =
        requireNotNull(javaClass.classLoader?.getResource("map-styles/$nombre.json")) { "falta map-styles/$nombre.json" }.readText()

    /** render-config.sh solo sustituye la URL base. */
    private fun renderizar(nombre: String): JsonObject =
        Json.parseToJsonElement(plantilla(nombre).replace("{{MAP_BASE_URL}}", "https://maps.devhooh.com")).jsonObject

    private fun capas(estilo: JsonObject) = estilo.getValue("layers").jsonArray.map { it.jsonObject }
    private fun capa(estilo: JsonObject, id: String, tipo: String) =
        capas(estilo).first { it["id"]?.jsonPrimitive?.content == id && it["type"]?.jsonPrimitive?.content == tipo }

    private fun json(texto: String): JsonElement = Json.parseToJsonElement(texto)
    private fun con(capa: JsonObject, clave: String, valor: JsonElement) = JsonObject(capa.toMutableMap().apply { put(clave, valor) })
    private fun conPintura(capa: JsonObject, vararg cambios: Pair<String, JsonElement>) =
        con(capa, "paint", JsonObject(capa.getValue("paint").jsonObject.toMutableMap().apply { cambios.forEach { (k, v) -> put(k, v) } }))

    private data class Via(val id: String, val clase: String, val color: String, val grosor: String)

    private val mayores = """["in","class","primary","secondary","tertiary","trunk"]"""
    private val autopista = """["==","class","motorway"]"""
    private val vias = listOf(
        Via("highway_major_casing", mayores, "\"#343d4a\"", """{"base":1.3,"stops":[[10,4],[20,23]]}"""),
        Via("highway_major_inner", mayores, "\"#596677\"", """{"base":1.3,"stops":[[10,2.8],[20,20]]}"""),
        Via("highway_major_subtle", mayores, "\"#3e4957\"", """{"stops":[[6,0],[8,2.3]]}"""),
        Via("highway_motorway_casing", autopista, "\"#394653\"", """{"base":1.4,"stops":[[5.8,0],[6,4.2],[20,40]]}"""),
        Via("highway_motorway_inner", autopista, """{"base":1,"stops":[[5.8,"hsla(0, 0%, 85%, 0.53)"],[6,"#69798c"]]}""", """{"base":1.4,"stops":[[4,2],[6,2.3],[20,30]]}"""),
        Via("highway_motorway_subtle", autopista, "\"#465363\"", """{"base":1.4,"stops":[[4,2],[6,1.6]]}"""),
    )

    @Test
    fun `destaca cada via sin reordenar ni cambiar su filtro, rango de zoom o interpolacion`() {
        val estilo = renderizar("dark")
        val ajustado = EstiloOscuroSala.ajustar(estilo)
        for (via in vias) {
            val original = capa(estilo, via.id, "line")
            assertEquals(JsonPrimitive("openmaptiles"), original["source"])
            assertEquals(JsonPrimitive("transportation"), original["source-layer"])
            assertEquals(json("""["all",["==","${'$'}type","LineString"],${via.clase}]"""), original["filter"])
            assertEquals(
                via.id,
                conPintura(original, "line-color" to json(via.color), "line-width" to json(via.grosor)),
                capa(ajustado, via.id, "line"),
            )
        }
    }

    @Test
    fun `aclara solo los suburbios y los neighbourhood de la capa mixta de lugares`() {
        val estilo = renderizar("dark")
        val ajustado = EstiloOscuroSala.ajustar(estilo)
        val suburb = capa(estilo, "place_suburb", "symbol")
        val otros = capa(estilo, "place_other", "symbol")
        assertEquals(JsonPrimitive("place"), suburb["source-layer"])
        assertEquals(JsonPrimitive("place"), otros["source-layer"])
        assertEquals(json("""["all",["==","${'$'}type","Point"],["==","class","suburb"]]"""), suburb["filter"])
        assertEquals(json("""["all",["==","${'$'}type","Point"],["in","class","hamlet","isolated_dwelling","neighbourhood"]]"""), otros["filter"])

        assertEquals(conPintura(suburb, "text-color" to JsonPrimitive("#e5edf7")), capa(ajustado, "place_suburb", "symbol"))
        // place_other también dibuja hamlet e isolated_dwelling: conservan su color original.
        val colorOriginal = otros.getValue("paint").jsonObject.getValue("text-color")
        val esperado = buildJsonArray {
            add(JsonPrimitive("match")); add(json("""["get","class"]""")); add(JsonPrimitive("neighbourhood"))
            add(JsonPrimitive("#e5edf7")); add(colorOriginal)
        }
        assertEquals(conPintura(otros, "text-color" to esperado), capa(ajustado, "place_other", "symbol"))
    }

    @Test
    fun `deja intactos los recursos, el orden y las capas ajenas, y no acumula ajustes`() {
        val estilo = renderizar("dark")
        val copia = renderizar("dark")
        val ajustado = EstiloOscuroSala.ajustar(estilo)
        assertEquals(copia, estilo)
        assertEquals(estilo.filterKeys { it != "layers" }, ajustado.filterKeys { it != "layers" })
        assertEquals(capas(estilo).map { it["id"] }, capas(ajustado).map { it["id"] })

        val cambiadas = capas(ajustado).zip(capas(estilo)).filter { (a, b) -> a != b }.map { it.first.getValue("id").jsonPrimitive.content }
        assertEquals((vias.map { it.id } + "place_other" + "place_suburb").sorted(), cambiadas.sorted())
        assertEquals(ajustado, EstiloOscuroSala.ajustar(estilo))
        assertSame(ajustado, EstiloOscuroSala.ajustar(ajustado))
        // Texto de entrada y salida: el JSON ajustado vuelve a leerse igual.
        assertEquals(ajustado, Json.parseToJsonElement(EstiloOscuroSala.ajustarJson(estilo.toString())))
    }

    @Test
    fun `no toca el tema claro, un estilo sin base ni capas con mismo id de otro tipo u origen`() {
        val claro = renderizar("bright")
        assertSame(claro, EstiloOscuroSala.ajustar(claro))
        val vacio = json("""{"version":8,"sources":{},"layers":[]}""").jsonObject
        assertSame(vacio, EstiloOscuroSala.ajustar(vacio))

        val oscuro = renderizar("dark")
        val fuentes = JsonObject(oscuro.getValue("sources").jsonObject + ("operacion" to json("""{"type":"geojson","data":{"type":"FeatureCollection","features":[]}}""")))
        val otro = JsonObject(
            oscuro.toMutableMap().apply {
                put("sources", fuentes)
                put(
                    "layers",
                    JsonArray(
                        listOf(
                            con(capa(oscuro, "highway_major_casing", "line"), "source", JsonPrimitive("operacion")),
                            con(capa(oscuro, "highway_major_inner", "line"), "source-layer", JsonPrimitive("otra")),
                            con(capa(oscuro, "place_other", "symbol"), "id", JsonPrimitive("highway_major_subtle")),
                            con(capa(oscuro, "place_suburb", "symbol"), "source-layer", JsonPrimitive("poi")),
                        )
                    ),
                )
            }
        )
        assertSame(otro, EstiloOscuroSala.ajustar(otro))
    }

    @Test
    fun `mantiene expresiones de zoom o datos no reconocidas en las propiedades modificables`() {
        val oscuro = renderizar("dark")
        val via = con(
            capa(oscuro, "highway_major_inner", "line"), "paint",
            json("""{"line-width":["interpolate",["linear"],["zoom"],10,1,20,9],"line-color":["match",["get","class"],"primary","#111111","#090909"]}"""),
        )
        val barrio = con(capa(oscuro, "place_other", "symbol"), "paint", json("""{"text-color":["step",["zoom"],"#757575",13,"#bbbbbb"]}"""))
        val variante = JsonObject(oscuro.toMutableMap().apply { put("layers", JsonArray(listOf(via, barrio))) })
        assertSame(variante, EstiloOscuroSala.ajustar(variante))
    }
}
