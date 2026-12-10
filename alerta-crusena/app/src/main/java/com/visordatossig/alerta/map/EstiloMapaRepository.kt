package com.visordatossig.alerta.map

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.coroutines.cancellation.CancellationException

/** Cómo cargar el estilo en MapLibre: la URL del servidor tal cual o el JSON del servidor ya ajustado. */
sealed interface EstiloMapa {
    data class Url(val url: String) : EstiloMapa
    data class Json(val json: String) : EstiloMapa
}

/** Respuesta del servidor de mapas a un pedido (condicional, con `If-None-Match`) del estilo. */
sealed interface RespuestaEstilo {
    data class Nuevo(val cuerpo: String, val etag: String?) : RespuestaEstilo
    /** 304: la copia guardada sigue vigente. */
    data object SinCambios : RespuestaEstilo
}

/** Descarga bloqueante del estilo; lanza si no hay red o el servidor responde con error. */
fun interface EstiloRed {
    fun descargar(url: String, etag: String?): RespuestaEstilo
}

/** Copia en disco del último estilo crudo del servidor (se ajusta al leerla, así un cambio de la app aplica enseguida). */
interface EstiloDisco {
    fun leer(): EstiloGuardado?
    fun guardar(estilo: EstiloGuardado)
}

@Serializable
data class EstiloGuardado(val url: String, val cuerpo: String, val etag: String?, val guardadoEn: Long)

/**
 * Estilo del mapa base (S35, T76). El claro (y cualquier otro) se carga desde su URL de maps.devhooh.com como siempre.
 * El oscuro se descarga del mismo servidor, se ajusta con [EstiloOscuroSala] (igual que la Sala de la web) y se carga
 * como JSON; las teselas, letras e íconos siguen saliendo de maps.devhooh.com. Para que sea rápido y aguante cortes de
 * red: copia en memoria y en disco; dentro de [ttlMs] no se pide nada; vencida, se revalida con el ETag; si la red
 * falla se usa la copia aunque esté vencida. Sin copia y sin poder descargar o ajustar, se carga la URL del servidor.
 */
class EstiloMapaRepository(
    private val red: EstiloRed,
    private val disco: EstiloDisco,
    private val reloj: () -> Long = System::currentTimeMillis,
    private val ttlMs: Long = TTL_MS,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) {
    private class Entrada(val guardado: EstiloGuardado, val ajustado: String)

    private val mutex = Mutex()
    private var memoria: Entrada? = null
    private var discoLeido = false

    suspend fun estilo(url: String): EstiloMapa {
        if (url != MapDefaults.STYLE_DARK) return EstiloMapa.Url(url)
        return withContext(io) { mutex.withLock { resolver(url) } }
    }

    private fun resolver(url: String): EstiloMapa {
        var actual = memoria?.takeIf { it.guardado.url == url }
        if (actual == null && !discoLeido) {
            discoLeido = true
            actual = runCatching { disco.leer() }.getOrNull()?.takeIf { it.url == url }?.let(::entrada)
        }
        val ahora = reloj()
        if (actual != null && ahora - actual.guardado.guardadoEn in 0 until ttlMs) {
            memoria = actual
            return EstiloMapa.Json(actual.ajustado)
        }
        try {
            actual = when (val respuesta = red.descargar(url, actual?.guardado?.etag)) {
                RespuestaEstilo.SinCambios -> actual?.let { Entrada(it.guardado.copy(guardadoEn = ahora), it.ajustado) }
                is RespuestaEstilo.Nuevo -> entrada(EstiloGuardado(url, respuesta.cuerpo, respuesta.etag, ahora))
                    ?: throw IOException("El estilo del servidor no es válido")
            }
            actual?.let { runCatching { disco.guardar(it.guardado) } }
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            // Sin red o respuesta rota: queda la copia que haya (aunque esté vencida).
        }
        memoria = actual
        return actual?.let { EstiloMapa.Json(it.ajustado) } ?: EstiloMapa.Url(url)
    }

    private fun entrada(guardado: EstiloGuardado): Entrada? =
        runCatching { Entrada(guardado, EstiloOscuroSala.ajustarJson(guardado.cuerpo)) }.getOrNull()

    companion object {
        /** TTL corto: un cambio del estilo en el servidor llega en minutos. */
        const val TTL_MS = 15 * 60 * 1000L
    }
}

/** Pedido al servidor de mapas con el cliente sin sesión (el token nunca sale hacia maps.devhooh.com). */
class OkHttpEstiloRed(cliente: OkHttpClient) : EstiloRed {
    private val cliente = cliente.newBuilder().callTimeout(8, TimeUnit.SECONDS).build()

    override fun descargar(url: String, etag: String?): RespuestaEstilo {
        val pedido = Request.Builder().url(url).apply { etag?.let { header("If-None-Match", it) } }.build()
        cliente.newCall(pedido).execute().use { r ->
            if (r.code == 304 && etag != null) return RespuestaEstilo.SinCambios
            if (!r.isSuccessful) throw IOException("HTTP ${r.code}")
            val cuerpo = r.body?.string() ?: throw IOException("Respuesta sin cuerpo")
            return RespuestaEstilo.Nuevo(cuerpo, r.header("ETag"))
        }
    }
}

/** Un archivo en la caché de la app; se escribe en uno temporal y se renombra. */
class ArchivoEstiloDisco(private val archivo: File, private val json: Json = Json { ignoreUnknownKeys = true }) : EstiloDisco {
    override fun leer(): EstiloGuardado? =
        archivo.takeIf { it.isFile }?.let { json.decodeFromString(EstiloGuardado.serializer(), it.readText()) }

    override fun guardar(estilo: EstiloGuardado) {
        archivo.parentFile?.mkdirs()
        val temporal = File(archivo.parentFile, archivo.name + ".tmp")
        temporal.writeText(json.encodeToString(EstiloGuardado.serializer(), estilo))
        if (!temporal.renameTo(archivo)) throw IOException("No se pudo guardar el estilo")
    }
}
