package com.visordatossig.alerta.network

import kotlinx.serialization.json.JsonElement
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

/** Incidentes (backend/docs/incidentes.md). Va por el cliente con `AuthInterceptor`. */
interface IncidentesApi {
    @GET("api/public/tipos-incidente")
    suspend fun tipos(): Response<Envelope<CatalogoData>>

    /** `bbox` = `minLon,minLat,maxLon,maxLat`. */
    @GET("api/public/incidentes")
    suspend fun publicos(@Query("bbox") bbox: String): Response<Envelope<FeatureCollectionPublica>>

    /**
     * Reporte ciudadano. `Idempotency-Key` es la clave local del reporte en la cola: la app nunca reenvía un reporte
     * ya confirmado, y la API responde 200 (`Idempotent-Replayed: true`) con el mismo reporte a un reintento con la
     * misma clave (backend/docs/incidentes.md), así que un corte entre el 201 y Room no crea un duplicado.
     */
    @Multipart
    @POST("api/incidentes")
    suspend fun reportar(
        @Header("Idempotency-Key") idempotencyKey: String,
        @Part("idTipo") idTipo: RequestBody,
        @Part("lat") lat: RequestBody,
        @Part("lon") lon: RequestBody,
        @Part("descripcion") descripcion: RequestBody?,
        @Part foto: MultipartBody.Part?,
    ): Response<Envelope<ReporteCreado>>

    @GET("api/incidentes/mios")
    suspend fun mios(): Response<Envelope<ItemsData<ReportePropio>>>

    /** Alerta de lluvia pública (backend/docs/alerta-lluvia.md): nivel, mensaje y cifras de Open-Meteo tal cual. */
    @GET("api/public/clima/alerta")
    suspend fun alertaLluvia(): Response<Envelope<com.visordatossig.alerta.clima.AlertaLluviaPublica>>

    // ---- Equipo (Validador, Cuadrilla o Administrador) ----

    @GET("api/incidentes")
    suspend fun bandeja(
        @Query("estado") estado: String,
        @Query("page") page: Int = 1,
        @Query("pageSize") pageSize: Int = 50,
    ): Response<Envelope<BandejaData>>

    @GET("api/incidentes/{id}")
    suspend fun detalle(@Path("id") id: String): Response<Envelope<DetalleIncidenteData>>

    @GET("api/incidentes/{id}/foto")
    suspend fun foto(@Path("id") id: String): Response<ResponseBody>

    @POST("api/incidentes/{id}/validar")
    suspend fun validar(@Path("id") id: String, @Body body: ValidarRequest): Response<Envelope<AccionIncidenteData>>

    @POST("api/incidentes/{id}/derivar")
    suspend fun derivar(@Path("id") id: String, @Body body: DerivarRequest): Response<Envelope<AccionIncidenteData>>

    @POST("api/incidentes/{id}/rechazar")
    suspend fun rechazar(@Path("id") id: String, @Body body: RechazarRequest): Response<Envelope<AccionIncidenteData>>

    @POST("api/incidentes/{id}/fusionar")
    suspend fun fusionar(@Path("id") id: String, @Body body: FusionarRequest): Response<Envelope<AccionIncidenteData>>

    @POST("api/incidentes/{id}/resolver")
    suspend fun resolver(@Path("id") id: String): Response<Envelope<AccionIncidenteData>>

    /** Entidades activas para derivar (Validador o Administrador, T12c): sin campos de administración. */
    @GET("api/entidades/activas")
    suspend fun entidades(): Response<Envelope<ItemsData<EntidadResponsable>>>

    @POST("api/rutas")
    suspend fun ruta(@Body body: RutaRequest): Response<Envelope<RutaData>>
}

/**
 * Servidor de mapas `maps.devhooh.com` (se usa tal cual, D11): Photon y OSRM desde el teléfono, para que el límite por
 * IP se aplique a cada dispositivo (plan §5.2, paso 1). Cliente sin `AuthInterceptor`: la sesión nunca sale de la API.
 */
interface MapServerApi {
    @GET("photon/api")
    suspend fun buscar(
        @Query("q") q: String,
        @Query("lat") lat: Double,
        @Query("lon") lon: Double,
        @Query("limit") limit: Int,
    ): Response<PhotonRespuesta>

    /** `coordenadas` = `lon,lat;lon,lat`. */
    @GET("osrm/route/v1/driving/{coordenadas}")
    suspend fun ruta(
        @Path("coordenadas", encoded = true) coordenadas: String,
        @Query("overview") overview: String = "full",
        @Query("geometries") geometries: String = "polyline6",
    ): Response<OsrmRespuesta>
}

@kotlinx.serialization.Serializable
data class PhotonRespuesta(val features: List<PhotonFeature> = emptyList())

@kotlinx.serialization.Serializable
data class PhotonFeature(val geometry: PuntoGeoJson? = null, val properties: Map<String, JsonElement> = emptyMap())

@kotlinx.serialization.Serializable
data class OsrmRespuesta(val code: String? = null, val routes: List<OsrmRuta> = emptyList())

@kotlinx.serialization.Serializable
data class OsrmRuta(val geometry: String? = null, val distance: Double? = null, val duration: Double? = null)
