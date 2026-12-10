package com.visordatossig.alerta.offline

import com.visordatossig.alerta.network.Envelope
import kotlinx.serialization.Serializable
import okhttp3.ResponseBody
import retrofit2.Response
import retrofit2.http.GET
import retrofit2.http.Query
import retrofit2.http.Streaming

/**
 * Copia sin conexión del ruteo (D43, PT-62, S32): endpoints de `backend/docs/ruteo.md` abiertos a toda cuenta de Alerta
 * con sesión (contrato C8). Van por el cliente con sesión.
 */
interface OfflineCopyApi {
    /** Metadatos del archivo de grafo cargado en la API. */
    @GET("api/grafo/vigente")
    suspend fun grafoVigente(): Response<Envelope<GrafoVigente>>

    /** Bytes del archivo de grafo (`ETag: "<sha256>"`). Se lee como flujo: la red de Santa Cruz pesa unos 3 MB. */
    @Streaming
    @GET("api/grafo/vigente/archivo")
    suspend fun archivoGrafo(): Response<ResponseBody>

    /**
     * Restricciones activas de la instantánea cargada que no terminaron ahora (incluidas las que empiezan después).
     * `desde` de la API es un filtro de vigencia, no de cambios: no hay consulta incremental, así que siempre se pide la
     * lista completa (sin `desde`, la API usa su hora). `geometria=true` (S32): cada restricción trae la línea de su tramo
     * para revisar en el teléfono las líneas de OSRM contra los bloqueos.
     */
    @GET("api/restricciones/vigentes")
    suspend fun restriccionesVigentes(@Query("geometria") geometria: Boolean = true): Response<Envelope<RestriccionesVigentes>>
}

/** `GET /api/grafo/vigente`. */
@Serializable
data class GrafoVigente(
    val idArchivoGrafo: Long,
    val idInstantanea: Long,
    val versionFormato: Int,
    val versionMotor: String = "",
    /** SHA-256 en hexadecimal (minúsculas) del archivo. */
    val sha256: String,
    val tamanoBytes: Long,
    val fechaInstantaneaOsm: String,
    val fechaGeneracion: String? = null,
)

/** `GET /api/restricciones/vigentes`. [sha256]: suma del grafo para el que valen las restricciones. */
@Serializable
data class RestriccionesVigentes(
    val idArchivoGrafo: Long,
    val idInstantanea: Long,
    val sha256: String,
    val desde: String? = null,
    val generadoEn: String,
    val restricciones: List<RestriccionVigente> = emptyList(),
)

/**
 * Una restricción: `tipo` Bloqueo o Penalizacion; `factor` en milésimas (null en un bloqueo); `hasta` null = sin fin;
 * [geometria]: línea del tramo (GeoJSON, con `geometria=true`).
 */
@Serializable
data class RestriccionVigente(
    val idTramo: Long,
    val tipo: String,
    val factor: Long? = null,
    val desde: String,
    val hasta: String? = null,
    val geometria: com.visordatossig.alerta.network.LineaGeoJson? = null,
)
