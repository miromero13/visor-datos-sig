package com.visordatossig.alerta.core

import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized

/**
 * Suite de equivalencia V38 (PT-61) en el dispositivo: libalerta_uniffi.so del APK (cargo ndk, por ABI) contra los
 * mismos casos de engine/fixtures/equivalence que .NET, WASM y la JVM. Los `.graph` y `.json` llegan como assets de
 * la prueba (sin copiarlos: app/build.gradle.kts) y `run` es el de engine/bindings/android/equivalence-shared.
 */
@RunWith(Parameterized::class)
class EquivalenceOnDeviceTest(private val file: String, private val id: String) {

    companion object {
        private val assets get() = InstrumentationRegistry.getInstrumentation().context.assets

        private val documents: Map<String, JsonObject> by lazy {
            assets.list("")!!.filter { it.endsWith(".json") }.sorted().associateWith { name ->
                Json.parseToJsonElement(assets.open(name).bufferedReader().use { it.readText() }).jsonObject
            }
        }

        private val graphs = HashMap<String, Graph>()

        @Synchronized
        private fun graphFor(doc: JsonObject): Graph {
            val name = doc["graph"]!!.jsonPrimitive.content
            return graphs.getOrPut(name) {
                val bytes = assets.open(name).use { it.readBytes() }
                assertEquals("tamaño de $name", doc["graph_bytes"]!!.jsonPrimitive.content.toInt(), bytes.size)
                Graph.fromBytes(bytes)
            }
        }

        @JvmStatic
        @Parameterized.Parameters(name = "{0} / {1}")
        fun cases(): List<Array<Any>> {
            check(documents.isNotEmpty()) { "Sin casos de equivalencia en los assets de la prueba" }
            return documents.flatMap { (file, doc) ->
                doc["queries"]!!.jsonArray.map { q -> arrayOf<Any>(file, q.jsonObject["id"]!!.jsonPrimitive.content) }
            }
        }

        @JvmStatic
        @AfterClass
        fun closeGraphs() {
            synchronized(this) {
                graphs.values.forEach { it.close() }
                graphs.clear()
            }
        }
    }

    @Test
    fun fixtureQueryMatchesExpected() {
        val doc = documents.getValue(file)
        val query = doc["queries"]!!.jsonArray.map { it.jsonObject }.single { it["id"]!!.jsonPrimitive.content == id }
        assertEquals("$file / $id", query["expected"], run(graphFor(doc), query))
    }
}
