package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.apiCall
import com.visordatossig.alerta.network.defaultMessageFor
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.modesFor
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.time.Clock

/** Validación, Cuadrilla o Administración (`AlertaEquipo`): las únicas cuentas que descargan la copia sin conexión. */
fun hasTeamRole(roles: Collection<String>): Boolean = modesFor(roles).any { it != Mode.Ciudadano }

/** Lo que el motor lee del archivo al cargarlo. */
data class GraphFileInfo(val formatVersion: Int)

/** Carga el archivo con el lector del motor (`Graph.fromBytes` valida el formato); lanza si no es válido. */
fun interface GraphValidator {
    fun validate(file: File): GraphFileInfo
}

sealed interface OfflineSyncResult {
    /** La cuenta no es del equipo: no se pidió nada a la API. */
    data object NotTeam : OfflineSyncResult
    data class Updated(val copy: OfflineCopy, val graphDownloaded: Boolean) : OfflineSyncResult
    /** No se actualizó; la copia anterior (si había) sigue igual. [retry]: vale la pena reintentar solo. */
    data class Failed(val message: String, val retry: Boolean) : OfflineSyncResult
}

/** Estado de la copia para la pantalla «Copia sin conexión». */
data class OfflineCopyState(
    val copy: OfflineCopy? = null,
    val running: Boolean = false,
    val lastError: String? = null,
)

object OfflineCopyMessages {
    const val NETWORK =
        "No pudimos conectar con Alerta Cruceña: la copia sin conexión no se actualizó. Se vuelve a intentar sola cuando haya señal."
    const val CHECKSUM =
        "El archivo de la red vial llegó incompleto o distinto del publicado: lo descartamos y seguís con la copia anterior."
    const val INVALID_GRAPH =
        "El archivo de la red vial no es válido para el motor de rutas: lo descartamos y seguís con la copia anterior."
    const val CHANGED =
        "La red vial cambió mientras se descargaba: seguís con la copia anterior y se vuelve a intentar."
    const val INVALID_RESTRICTIONS =
        "No pudimos leer las restricciones recibidas: seguís con la copia anterior."
    const val STORAGE = "No pudimos guardar la copia sin conexión en el teléfono: seguís con la copia anterior."
    const val NO_COPY =
        "Sin conexión y sin copia de la red vial en este teléfono: no podemos calcular la ruta. Cuando tengas señal, abrí " +
            "«Copia sin conexión» en el menú de tu cuenta y tocá «Actualizar ahora»."
}

/**
 * Descarga la copia sin conexión (D43, PT-62) para las cuentas del equipo. Con conexión: metadatos del grafo vigente; el
 * archivo solo si cambió su suma; verificación de tamaño, SHA-256, `ETag` y lectura con el motor; restricciones vigentes
 * (completas) del mismo grafo. Recién con todo verificado reemplaza la copia guardada; si algo falla, la anterior queda.
 * Una descarga a la vez (la usan WorkManager y «Actualizar ahora»).
 */
class OfflineCopySync(
    private val api: OfflineCopyApi,
    private val store: OfflineCopyStore,
    private val validator: GraphValidator,
    private val clock: Clock,
    private val io: CoroutineDispatcher = Dispatchers.IO,
) {
    private val mutex = Mutex()
    private val _state by lazy { MutableStateFlow(OfflineCopyState(copy = store.current())) }
    val state: StateFlow<OfflineCopyState> get() = _state

    suspend fun sync(roles: Collection<String>): OfflineSyncResult {
        if (!hasTeamRole(roles)) return OfflineSyncResult.NotTeam
        return mutex.withLock {
            _state.update { it.copy(running = true) }
            val result = withContext(io) {
                try {
                    download()
                } catch (e: CancellationException) {
                    throw e
                } catch (_: Exception) {
                    // Guardar en el teléfono falló (sin espacio, por ejemplo): la copia anterior queda.
                    OfflineSyncResult.Failed(OfflineCopyMessages.STORAGE, retry = true)
                }
            }
            _state.update {
                when (result) {
                    is OfflineSyncResult.Updated -> OfflineCopyState(copy = result.copy)
                    is OfflineSyncResult.Failed -> it.copy(running = false, lastError = result.message)
                    OfflineSyncResult.NotTeam -> it.copy(running = false)
                }
            }
            result
        }
    }

    /** Borra la copia (espera a que termine una descarga en curso). */
    suspend fun clear() {
        mutex.withLock {
            withContext(io) { store.clear() }
            _state.value = OfflineCopyState()
        }
    }

    private suspend fun download(): OfflineSyncResult {
        val grafo = when (val r = apiCall { api.grafoVigente() }) {
            is ApiResult.Ok -> r.data
            else -> return failure(r)
        }
        if (!SHA256.matches(grafo.sha256) || grafo.tamanoBytes <= 0) return OfflineSyncResult.Failed(OfflineCopyMessages.CHECKSUM, retry = true)
        val previous = store.current()
        // El archivo solo se descarga si cambió su suma (o no hay copia).
        val downloaded = if (previous?.grafo?.sha256 == grafo.sha256) null else when (val r = downloadGraph(grafo)) {
            is GraphDownload.Ok -> r.file
            is GraphDownload.Error -> return r.result
        }
        try {
            val restricciones = when (val r = apiCall { api.restriccionesVigentes() }) {
                is ApiResult.Ok -> r.data
                else -> return failure(r)
            }
            if (restricciones.sha256.lowercase() != grafo.sha256) return OfflineSyncResult.Failed(OfflineCopyMessages.CHANGED, retry = true)
            if (restricciones.restricciones.any { it.toSpec() == null } || parseInstant(restricciones.generadoEn) == null) {
                return OfflineSyncResult.Failed(OfflineCopyMessages.INVALID_RESTRICTIONS, retry = false)
            }
            val now = clock.instant().toString()
            val copy = OfflineCopy(
                grafo = grafo,
                grafoDescargadoEn = if (downloaded != null || previous == null) now else previous.grafoDescargadoEn,
                restricciones = restricciones.restricciones,
                restriccionesAl = restricciones.generadoEn,
                restriccionesDescargadasEn = now,
            )
            store.commit(copy, downloaded)
            return OfflineSyncResult.Updated(copy, graphDownloaded = downloaded != null)
        } finally {
            downloaded?.takeIf { it.exists() }?.delete()
        }
    }

    private sealed interface GraphDownload {
        data class Ok(val file: File) : GraphDownload
        data class Error(val result: OfflineSyncResult.Failed) : GraphDownload
    }

    /** Descarga a un temporal calculando SHA-256; tamaño, suma, `ETag` y motor tienen que coincidir con los metadatos. */
    private suspend fun downloadGraph(grafo: GrafoVigente): GraphDownload {
        val response = try {
            api.archivoGrafo()
        } catch (_: IOException) {
            return GraphDownload.Error(OfflineSyncResult.Failed(OfflineCopyMessages.NETWORK, retry = true))
        }
        val body = response.body()
        if (!response.isSuccessful || body == null) {
            response.errorBody()?.close()
            val status = response.code()
            return GraphDownload.Error(OfflineSyncResult.Failed(defaultMessageFor(status), retry = retryable(status)))
        }
        val file = store.newDownloadFile()
        val digest = MessageDigest.getInstance("SHA-256")
        var total = 0L
        try {
            body.use {
                it.byteStream().use { input ->
                    FileOutputStream(file).use { out ->
                        val buffer = ByteArray(64 * 1024)
                        while (true) {
                            val n = input.read(buffer)
                            if (n < 0) break
                            total += n
                            if (total > grafo.tamanoBytes) break // más largo que lo anunciado: no se sigue leyendo
                            digest.update(buffer, 0, n)
                            out.write(buffer, 0, n)
                        }
                        out.fd.sync()
                    }
                }
            }
        } catch (_: IOException) {
            file.delete()
            return GraphDownload.Error(OfflineSyncResult.Failed(OfflineCopyMessages.NETWORK, retry = true))
        }
        val sha = digest.digest().joinToString("") { "%02x".format(it) }
        val etag = response.headers()["ETag"]?.trim()?.removePrefix("W/")?.trim('"')?.lowercase()
        if (total != grafo.tamanoBytes || sha != grafo.sha256 || (etag != null && etag != grafo.sha256)) {
            file.delete()
            return GraphDownload.Error(OfflineSyncResult.Failed(OfflineCopyMessages.CHECKSUM, retry = true))
        }
        val info = runCatching { validator.validate(file) }.getOrNull()
        if (info == null || info.formatVersion != grafo.versionFormato) {
            file.delete()
            return GraphDownload.Error(OfflineSyncResult.Failed(OfflineCopyMessages.INVALID_GRAPH, retry = false))
        }
        return GraphDownload.Ok(file)
    }

    private fun failure(result: ApiResult<*>): OfflineSyncResult.Failed = when (result) {
        is ApiResult.Network -> OfflineSyncResult.Failed(OfflineCopyMessages.NETWORK, retry = true)
        is ApiResult.Problem -> OfflineSyncResult.Failed(result.message, retry = retryable(result.status))
        is ApiResult.Ok -> error("no es un error")
    }

    /** Sin red, 408, 429 o 5xx: se reintenta. 401/403 (sin sesión o sin rol del equipo en la API) y 4xx: no. */
    private fun retryable(status: Int): Boolean = status == 408 || status == 429 || status >= 500

    private companion object {
        val SHA256 = Regex("^[0-9a-f]{64}$")
    }
}
