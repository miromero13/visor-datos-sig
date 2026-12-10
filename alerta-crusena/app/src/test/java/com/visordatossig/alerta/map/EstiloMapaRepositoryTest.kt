package com.visordatossig.alerta.map

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException

/** S35 (T76): estilo oscuro del servidor, ajustado en el teléfono, con caché (ETag + TTL corto) y respaldo a la URL. */
class EstiloMapaRepositoryTest {

    private val oscuroCrudo = requireNotNull(javaClass.classLoader?.getResource("map-styles/dark.json")).readText()
        .replace("{{MAP_BASE_URL}}", "https://maps.devhooh.com")
    private val ajustadoEsperado = EstiloOscuroSala.ajustar(Json.parseToJsonElement(oscuroCrudo).jsonObject)

    private class RedFalsa(var respuesta: () -> RespuestaEstilo) : EstiloRed {
        val pedidos = mutableListOf<Pair<String, String?>>()
        override fun descargar(url: String, etag: String?): RespuestaEstilo {
            pedidos += url to etag
            return respuesta()
        }
    }

    private class DiscoFalso(var guardado: EstiloGuardado? = null, val fallaAlLeer: Boolean = false) : EstiloDisco {
        var lecturas = 0
        val escrituras = mutableListOf<EstiloGuardado>()
        override fun leer(): EstiloGuardado? {
            lecturas++
            if (fallaAlLeer) throw IOException("disco")
            return guardado
        }
        override fun guardar(estilo: EstiloGuardado) {
            escrituras += estilo
            guardado = estilo
        }
    }

    private var ahora = 1_000_000L
    private fun repo(red: EstiloRed, disco: EstiloDisco) =
        EstiloMapaRepository(red, disco, reloj = { ahora }, ttlMs = 60_000L, io = Dispatchers.Unconfined)

    private fun ajustado(estilo: EstiloMapa) = Json.parseToJsonElement((estilo as EstiloMapa.Json).json)

    @Test
    fun `el tema claro sigue cargando la URL del servidor sin pedir ni leer nada`() = runTest {
        val red = RedFalsa { error("no debe pedir") }
        val disco = DiscoFalso()
        assertEquals(EstiloMapa.Url(MapDefaults.STYLE_BRIGHT), repo(red, disco).estilo(MapDefaults.STYLE_BRIGHT))
        assertEquals(emptyList<Pair<String, String?>>(), red.pedidos)
        assertEquals(0, disco.lecturas)
    }

    @Test
    fun `el oscuro se descarga del servidor, se ajusta y se guarda con su ETag`() = runTest {
        val red = RedFalsa { RespuestaEstilo.Nuevo(oscuroCrudo, "\"v1\"") }
        val disco = DiscoFalso()
        val estilo = repo(red, disco).estilo(MapDefaults.STYLE_DARK)
        assertEquals(ajustadoEsperado, ajustado(estilo))
        assertEquals(listOf(MapDefaults.STYLE_DARK to null), red.pedidos)
        assertEquals(listOf(EstiloGuardado(MapDefaults.STYLE_DARK, oscuroCrudo, "\"v1\"", ahora)), disco.escrituras)
    }

    @Test
    fun `dentro del TTL no vuelve a pedir y al vencer revalida con el ETag`() = runTest {
        val red = RedFalsa { RespuestaEstilo.Nuevo(oscuroCrudo, "\"v1\"") }
        val disco = DiscoFalso()
        val repo = repo(red, disco)
        repo.estilo(MapDefaults.STYLE_DARK)
        ahora += 59_000L
        assertEquals(ajustadoEsperado, ajustado(repo.estilo(MapDefaults.STYLE_DARK)))
        assertEquals(1, red.pedidos.size)

        ahora += 2_000L
        red.respuesta = { RespuestaEstilo.SinCambios }
        assertEquals(ajustadoEsperado, ajustado(repo.estilo(MapDefaults.STYLE_DARK)))
        assertEquals(MapDefaults.STYLE_DARK to "\"v1\"", red.pedidos.last())
        assertEquals(EstiloGuardado(MapDefaults.STYLE_DARK, oscuroCrudo, "\"v1\"", ahora), disco.guardado)
    }

    @Test
    fun `sin red y sin copia carga la URL del estilo oscuro del servidor`() = runTest {
        val red = RedFalsa { throw IOException("sin red") }
        assertEquals(EstiloMapa.Url(MapDefaults.STYLE_DARK), repo(red, DiscoFalso()).estilo(MapDefaults.STYLE_DARK))
    }

    @Test
    fun `una respuesta que no es un estilo valido cae a la URL del servidor`() = runTest {
        val red = RedFalsa { RespuestaEstilo.Nuevo("<html>502</html>", null) }
        val disco = DiscoFalso()
        assertEquals(EstiloMapa.Url(MapDefaults.STYLE_DARK), repo(red, disco).estilo(MapDefaults.STYLE_DARK))
        assertEquals(emptyList<EstiloGuardado>(), disco.escrituras)
    }

    @Test
    fun `con la copia vencida y la red caida o rota sigue usando la copia`() = runTest {
        val disco = DiscoFalso(EstiloGuardado(MapDefaults.STYLE_DARK, oscuroCrudo, "\"v1\"", ahora - 3_600_000L))
        val caida = RedFalsa { throw IOException("sin red") }
        assertEquals(ajustadoEsperado, ajustado(repo(caida, disco).estilo(MapDefaults.STYLE_DARK)))
        assertEquals(listOf(MapDefaults.STYLE_DARK to "\"v1\""), caida.pedidos)

        val rota = RedFalsa { RespuestaEstilo.Nuevo("{no es json", "\"v2\"") }
        assertEquals(ajustadoEsperado, ajustado(repo(rota, disco).estilo(MapDefaults.STYLE_DARK)))
        assertEquals(emptyList<EstiloGuardado>(), disco.escrituras)
    }

    @Test
    fun `al abrir la app usa la copia del disco vigente sin pedir a la red`() = runTest {
        val disco = DiscoFalso(EstiloGuardado(MapDefaults.STYLE_DARK, oscuroCrudo, "\"v1\"", ahora - 10_000L))
        val red = RedFalsa { error("no debe pedir") }
        assertEquals(ajustadoEsperado, ajustado(repo(red, disco).estilo(MapDefaults.STYLE_DARK)))
        assertTrue(red.pedidos.isEmpty())
    }

    @Test
    fun `la copia en archivo sobrevive a reabrir la app`() {
        val dir = java.nio.file.Files.createTempDirectory("estilo-mapa").toFile()
        try {
            val archivo = java.io.File(dir, "mapa/estilo-oscuro.json")
            assertEquals(null, ArchivoEstiloDisco(archivo).leer())
            val guardado = EstiloGuardado(MapDefaults.STYLE_DARK, oscuroCrudo, "\"v1\"", ahora)
            ArchivoEstiloDisco(archivo).guardar(guardado)
            assertEquals(guardado, ArchivoEstiloDisco(archivo).leer())
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `una copia de otra URL o un disco que falla se ignoran`() = runTest {
        val ajena = DiscoFalso(EstiloGuardado("https://maps.devhooh.com/styles/otro.json", oscuroCrudo, "\"x\"", ahora))
        val red = RedFalsa { RespuestaEstilo.Nuevo(oscuroCrudo, "\"v1\"") }
        assertEquals(ajustadoEsperado, ajustado(repo(red, ajena).estilo(MapDefaults.STYLE_DARK)))
        assertEquals(listOf(MapDefaults.STYLE_DARK to null), red.pedidos)

        val roto = DiscoFalso(fallaAlLeer = true)
        assertEquals(ajustadoEsperado, ajustado(repo(red, roto).estilo(MapDefaults.STYLE_DARK)))
    }
}
