package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.ApiJson
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.io.File
import java.io.FileOutputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption

/**
 * Copia sin conexión guardada en el teléfono: metadatos del grafo, restricciones y horas de descarga. El archivo de grafo
 * va aparte ([graphFileName]). Horas en ISO 8601: [restriccionesAl] es `generadoEn` de la API (la hora de la copia de
 * restricciones que se muestra); las `…DescargadaEn` son la hora del teléfono.
 */
@Serializable
data class OfflineCopy(
    val grafo: GrafoVigente,
    val grafoDescargadoEn: String,
    val restricciones: List<RestriccionVigente>,
    val restriccionesAl: String,
    val restriccionesDescargadasEn: String,
) {
    val graphFileName: String get() = "grafo-${grafo.sha256}.graph"
}

/**
 * Archivos de la copia en almacenamiento privado de la app (`filesDir/ruteo-sin-conexion`, fuera de las copias de
 * seguridad). Reemplazo atómico: el grafo nuevo se escribe completo en un temporal, se renombra a `grafo-<sha256>.graph`
 * y recién después se reemplaza `copia.json` (también por renombrado). Si el proceso muere en el medio, `copia.json`
 * sigue apuntando al grafo anterior, que no se borra hasta ese momento: siempre queda la última copia válida.
 */
class OfflineCopyStore(private val dir: File, private val json: Json = ApiJson) {

    private val copyFile get() = File(dir, COPY_FILE)

    /** La copia guardada, o null si no hay, no se puede leer o falta su archivo de grafo. */
    @Synchronized
    fun current(): OfflineCopy? {
        val file = copyFile
        if (!file.isFile) return null
        val copy = runCatching { json.decodeFromString(OfflineCopy.serializer(), file.readText()) }.getOrNull() ?: return null
        val graph = graphFile(copy)
        return copy.takeIf { graph.isFile && graph.length() == it.grafo.tamanoBytes }
    }

    fun graphFile(copy: OfflineCopy): File = File(dir, copy.graphFileName)

    /** Temporal para una descarga, en la misma carpeta (el renombrado final es atómico). */
    @Synchronized
    fun newDownloadFile(): File {
        dir.mkdirs()
        return File.createTempFile(TEMP_PREFIX, ".tmp", dir)
    }

    /**
     * Guarda [copy]. [downloadedGraph]: el archivo nuevo ya verificado (suma, tamaño y motor), o null si el grafo de la
     * copia anterior sigue siendo el mismo. Borra después lo que ya no usa (grafo anterior y temporales).
     */
    @Synchronized
    fun commit(copy: OfflineCopy, downloadedGraph: File?) {
        dir.mkdirs()
        val graph = graphFile(copy)
        if (downloadedGraph != null) move(downloadedGraph, graph)
        check(graph.isFile && graph.length() == copy.grafo.tamanoBytes) { "Falta el archivo de grafo de la copia" }
        val temp = File(dir, "$COPY_FILE.tmp")
        FileOutputStream(temp).use { out ->
            out.write(json.encodeToString(OfflineCopy.serializer(), copy).encodeToByteArray())
            out.fd.sync()
        }
        move(temp, copyFile)
        dir.listFiles()?.filter { it.name != COPY_FILE && it.name != copy.graphFileName }?.forEach { it.delete() }
    }

    /** Borra la copia (cierre de sesión o cuenta sin rol de equipo). */
    @Synchronized
    fun clear() {
        dir.listFiles()?.forEach { it.delete() }
    }

    private fun move(from: File, to: File) {
        Files.move(from.toPath(), to.toPath(), StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING)
    }

    companion object {
        const val DIRECTORY = "ruteo-sin-conexion"
        const val COPY_FILE = "copia.json"
        private const val TEMP_PREFIX = "descarga-"
    }
}
