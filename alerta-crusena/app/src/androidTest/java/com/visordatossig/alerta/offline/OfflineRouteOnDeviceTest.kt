package com.visordatossig.alerta.offline

import androidx.test.platform.app.InstrumentationRegistry
import com.visordatossig.alerta.route.LatLon
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized
import java.io.File
import java.nio.file.Files
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset

/**
 * V39 (Etapa 7, D43) en el dispositivo: libalerta_uniffi.so del APK lee el grafo de la copia guardada (verificado con el
 * mismo lector que en la descarga) y calcula, sin red, la misma ruta que `POST /api/rutas` con las mismas restricciones.
 * Casos compartidos con la prueba en la JVM (src/sharedTest); grafos sintéticos de engine/fixtures/equivalence.
 */
@RunWith(Parameterized::class)
class OfflineRouteOnDeviceTest(private val case: V39Case) {

    companion object {
        private val assets get() = InstrumentationRegistry.getInstrumentation().context.assets

        @JvmStatic
        @Parameterized.Parameters(name = "{0}")
        fun cases(): List<V39Case> =
            V39Cases.load(assets.list("")!!.toList()) { name -> assets.open(name).use { it.readBytes() } }
                .also { check(it.size == 10) { "Se esperaban 10 casos V39, hay ${it.size}" } }
    }

    private val dir: File = Files.createTempDirectory(
        InstrumentationRegistry.getInstrumentation().targetContext.cacheDir.toPath(), "v39-",
    ).toFile()

    @After
    fun cleanUp() {
        dir.deleteRecursively()
    }

    @Test
    fun theOfflineRouteEqualsTheApiRoute() = runBlocking {
        val store = OfflineCopyStore(dir)
        val file = store.newDownloadFile().apply { writeBytes(case.graphBytes) }
        assertEquals(case.grafo.versionFormato, AlertaCoreGraphValidator.validate(file).formatVersion)
        store.commit(
            OfflineCopy(case.grafo, "2026-12-09T15:00:00Z", case.restricciones.restricciones, case.restricciones.generadoEn, "2026-12-09T15:00:00Z"),
            file,
        )

        val clock = Clock.fixed(Instant.ofEpochSecond(case.t), ZoneOffset.UTC)
        val router = AlertaCoreOfflineRouter(store, clock, OfflineRouteOptions(case.maxSnapCm), Dispatchers.Default)

        assertEquals(case.toString(), OfflineRouteResult.Computed(case.api), router.route(case.origin, case.destination))
    }

    @Test
    fun withoutACopyThereIsNoOfflineRoute() = runBlocking {
        val router = AlertaCoreOfflineRouter(OfflineCopyStore(dir), Clock.systemUTC())
        assertEquals(OfflineRouteResult.NoCopy, router.route(LatLon(-17.78, -63.18), LatLon(-17.80, -63.20)))
    }
}
