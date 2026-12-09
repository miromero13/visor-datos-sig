package com.visordatossig.alerta.network

import kotlinx.serialization.Serializable
import okhttp3.ResponseBody
import retrofit2.Response
import retrofit2.http.Body
import retrofit2.http.DELETE
import retrofit2.http.GET
import retrofit2.http.PATCH
import retrofit2.http.POST
import retrofit2.http.Path

/** Lugares guardados (`/api/lugares`, backend/docs/notificaciones.md). Va por el cliente con `AuthInterceptor`. */
interface LugaresApi {
    @GET("api/lugares")
    suspend fun listar(): Response<Envelope<LugaresData>>

    @POST("api/lugares")
    suspend fun agregar(@Body body: LugarRequest): Response<Envelope<LugarGuardado>>

    @PATCH("api/lugares/{id}")
    suspend fun actualizar(@Path("id") id: String, @Body body: LugarPatchRequest): Response<Envelope<LugarGuardado>>

    @DELETE("api/lugares/{id}")
    suspend fun eliminar(@Path("id") id: String): Response<ResponseBody>
}

/** Dispositivos push (`/api/push/dispositivos`). La API nunca devuelve el token. */
interface PushApi {
    @POST("api/push/dispositivos")
    suspend fun registrar(@Body body: DispositivoRequest): Response<Envelope<DispositivoPush>>

    @DELETE("api/push/dispositivos/{id}")
    suspend fun eliminar(@Path("id") id: String): Response<ResponseBody>
}

@Serializable
data class LugarGuardado(
    val id: String,
    val nombre: String,
    val lat: Double,
    val lon: Double,
    val recibirAvisos: Boolean = true,
    val fechaAlta: String? = null,
)

/** `GET /api/lugares`: del más antiguo al más nuevo; [maximo] es el límite por cuenta del servidor. */
@Serializable
data class LugaresData(val items: List<LugarGuardado> = emptyList(), val maximo: Int? = null)

@Serializable
data class LugarRequest(val nombre: String, val lat: Double, val lon: Double, val recibirAvisos: Boolean)

/** `PATCH /api/lugares/{id}`: solo los campos no nulos viajan en el JSON (`explicitNulls = false`). */
@Serializable
data class LugarPatchRequest(val nombre: String? = null, val recibirAvisos: Boolean? = null)

@Serializable
data class DispositivoRequest(val token: String, val plataforma: String = "Android", val avisosPendientes: Boolean = false)

@Serializable
data class DispositivoPush(
    val id: String,
    val plataforma: String? = null,
    val activo: Boolean = true,
    val avisosPendientes: Boolean = false,
    val fechaRegistro: String? = null,
)
