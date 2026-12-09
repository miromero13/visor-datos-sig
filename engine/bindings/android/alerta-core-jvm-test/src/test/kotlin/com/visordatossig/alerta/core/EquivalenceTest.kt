package com.visordatossig.alerta.core

import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized

/**
 * Suite de equivalencia V38 (PT-61) para el enlace Kotlin (UniFFI + JNA en el host):
 * carga cada `.graph` de `engine/fixtures/equivalence/` y exige que cada consulta
 * reproduzca exactamente su `expected` (la referencia es la prueba de Rust). Las consultas se
 * ejecutan con `run` de equivalence-shared (el mismo código corre en el dispositivo).
 */
@RunWith(Parameterized::class)
class EquivalenceTest(private val file: String, private val id: String) {

    companion object {
        val fixturesDir = File(System.getProperty("alerta.fixtures.dir"))

        fun documents(): List<Pair<String, JsonObject>> =
            fixturesDir.listFiles { f -> f.name.endsWith(".json") }!!
                .sortedBy { it.name }
                .map { it.name to Json.parseToJsonElement(it.readText()).jsonObject }

        private val graphs = HashMap<String, Graph>()

        @Synchronized
        fun graphFor(doc: JsonObject): Graph {
            val name = doc["graph"]!!.jsonPrimitive.content
            return graphs.getOrPut(name) { Graph.fromBytes(File(fixturesDir, name).readBytes()) }
        }

        @JvmStatic
        @Parameterized.Parameters(name = "{0} / {1}")
        fun cases(): List<Array<Any>> = documents().flatMap { (file, doc) ->
            doc["queries"]!!.jsonArray.map { q -> arrayOf<Any>(file, q.jsonObject["id"]!!.jsonPrimitive.content) }
        }
    }

    @Test
    fun fixtureQueryMatchesExpected() {
        val doc = documents().single { it.first == file }.second
        val query = doc["queries"]!!.jsonArray.map { it.jsonObject }.single { it["id"]!!.jsonPrimitive.content == id }
        assertEquals("$file / $id", query["expected"], run(graphFor(doc), query))
    }
}
