package com.visordatossig.alerta.network

import kotlinx.serialization.Serializable
import okhttp3.MultipartBody
import okhttp3.RequestBody
import okhttp3.ResponseBody
import retrofit2.Response
import retrofit2.http.Body
import retrofit2.http.GET
import retrofit2.http.Header
import retrofit2.http.Multipart
import retrofit2.http.POST
import retrofit2.http.Part
import retrofit2.http.Path
import retrofit2.http.Query

/**
 * Órdenes y ejecuciones de cuadrilla (Etapa 7, §7.4, §8, backend/docs/cuadrillas.md).
 * Va siempre por el cliente autenticado (`AuthInterceptor`). El servidor exige el rol `Cuadrilla`.
 */
interface CuadrillasApi {
    @GET("api/cuadrillas/mis-ordenes")
    suspend fun misOrdenes(@Query("estado") estado: String? = null): Response<Envelope<OrdenesCuadrillaData>>

    @GET("api/cuadrillas/ordenes/{id}")
    suspend fun orden(@Path("id") id: String): Response<Envelope<OrdenCuadrilla>>

    @Multipart
    @POST("api/cuadrillas/ordenes/{id}/ejecutar")
    suspend fun ejecutar(
        @Path("id") id: String,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Part("resultado") resultado: RequestBody,
        @Part("observacion") observacion: RequestBody?,
        @Part("lat") lat: RequestBody?,
        @Part("lon") lon: RequestBody?,
        @Part("fechaDispositivo") fechaDispositivo: RequestBody,
        @Part foto: MultipartBody.Part?,
    ): Response<Envelope<EjecucionRespuesta>>

    /** Posición del turno (S29, D1, contrato C7): 204; 400 coordenadas inválidas; 403 sin rol `Cuadrilla`. */
    @POST("api/cuadrillas/posicion")
    suspend fun posicion(@Body body: PosicionCuadrillaRequest): Response<ResponseBody>
}

/**
 * Cuerpo de `POST /api/cuadrillas/posicion` (C7). [fechaDispositivo]: ISO 8601 con la zona del teléfono;
 * [ejecucionesEnCola]: ejecuciones guardadas en Room que todavía no se enviaron; [turno]: `activo` o `fin`.
 * Los opcionales que el GPS no informa no viajan (`explicitNulls = false`).
 */
@Serializable
data class PosicionCuadrillaRequest(
    val lat: Double,
    val lon: Double,
    val precisionM: Double? = null,
    val rumboGrados: Double? = null,
    val velocidadMs: Double? = null,
    val fechaDispositivo: String,
    val ejecucionesEnCola: Int,
    val turno: String,
)

@Serializable
data class OrdenesCuadrillaData(val items: List<OrdenCuadrilla> = emptyList())

@Serializable
data class OrdenIncidente(
    val id: String,
    val codigoSeguimiento: String? = null,
    val idTipo: Int? = null,
    val tipo: String? = null,
    val categoria: String? = null,
    val estado: String? = null,
    val lat: Double,
    val lon: Double,
    val descripcion: String? = null,
    val tieneFoto: Boolean = false,
    val fotoUrl: String? = null,
    val vigenteHasta: String? = null,
)

@Serializable
data class EjecucionCuadrilla(
    val id: String,
    val idOrden: String,
    val resultado: String,
    val observacion: String? = null,
    val lat: Double? = null,
    val lon: Double? = null,
    val fechaDispositivo: String? = null,
    val fechaRecepcion: String? = null,
    val tieneFoto: Boolean = false,
    val fotoUrl: String? = null,
)

@Serializable
data class OrdenCuadrilla(
    val id: String,
    val tipo: String,
    val estado: String,
    val prioridad: String,
    val indicaciones: String? = null,
    val fechaAsignacion: String? = null,
    val fechaCierre: String? = null,
    val ultimoResultado: String? = null,
    val incidente: OrdenIncidente? = null,
    val tramosAfectados: List<Long> = emptyList(),
    val tramosSugeridos: List<Long> = emptyList(),
    val ejecuciones: List<EjecucionCuadrilla> = emptyList(),
) {
    val abierta: Boolean get() = estado.equals("Asignada", ignoreCase = true) || estado.equals("Observada", ignoreCase = true)

    fun resumen(): String {
        val base = incidente?.tipo ?: "Orden $tipo"
        val code = incidente?.codigoSeguimiento?.takeIf { it.isNotBlank() }
        return if (code != null) "$base · $code" else base
    }
}

@Serializable
data class EjecucionRespuesta(
    val ejecucion: EjecucionCuadrilla,
    val orden: OrdenCuadrilla,
)
