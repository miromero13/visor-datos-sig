package com.visordatossig.alerta.testing

import com.visordatossig.alerta.core.engineVersion
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.Envelope
import com.visordatossig.alerta.offline.GrafoVigente
import com.visordatossig.alerta.offline.RestriccionesVigentes
import okhttp3.mockwebserver.MockResponse
import okio.Buffer
import org.junit.Assume
import java.io.File
import java.time.Clock
import java.time.Instant
import java.time.ZoneId
import java.time.ZoneOffset

/** Solo pruebas: reloj que se puede adelantar. */
class MutableClock(var now: Instant) : Clock() {
    override fun getZone(): ZoneId = ZoneOffset.UTC
    override fun withZone(zone: ZoneId?): Clock = this
    override fun instant(): Instant = now
}

/** Solo pruebas: respuestas con la forma real de `backend/docs/ruteo.md`. */
object OfflineResponses {
    fun metadata(grafo: GrafoVigente): MockResponse =
        MockResponse().setBody(ApiJson.encodeToString(Envelope.serializer(GrafoVigente.serializer()), Envelope(grafo)))

    fun file(bytes: ByteArray, etag: String?): MockResponse = MockResponse()
        .setHeader("Content-Type", "application/octet-stream")
        .setHeader("Cache-Control", "private, no-cache")
        .apply { if (etag != null) setHeader("ETag", "\"$etag\"") }
        .setBody(Buffer().write(bytes))

    fun restrictions(r: RestriccionesVigentes): MockResponse =
        MockResponse().setBody(ApiJson.encodeToString(Envelope.serializer(RestriccionesVigentes.serializer()), Envelope(r)))
}

/**
 * Solo pruebas: el motor real en la JVM (JNA con libalerta_uniffi del host, `jna.library.path` en app/build.gradle.kts).
 * Sin la biblioteca la prueba se salta con el aviso (en CI hace falta `cargo build --release -p alerta-uniffi`).
 */
object HostEngine {
    val available: Boolean by lazy { runCatching { engineVersion().isNotEmpty() }.getOrDefault(false) }

    fun assume() = Assume.assumeTrue(
        "Falta libalerta_uniffi del host en ${System.getProperty("jna.library.path")}: cd engine && cargo build --release -p alerta-uniffi",
        available,
    )

    val fixturesDir: File get() = File(System.getProperty("alerta.fixtures.dir") ?: "../../engine/fixtures/equivalence")

    fun fixture(name: String): ByteArray = File(fixturesDir, name).readBytes()

    fun fixtureNames(): List<String> = fixturesDir.list()!!.toList()
}
