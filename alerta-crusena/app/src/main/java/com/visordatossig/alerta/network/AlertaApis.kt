package com.visordatossig.alerta.network

import okhttp3.ResponseBody
import retrofit2.Call
import retrofit2.Response
import retrofit2.http.Body
import retrofit2.http.DELETE
import retrofit2.http.GET
import retrofit2.http.Header
import retrofit2.http.POST

/** Endpoints de sesión: van por el cliente sin `AuthInterceptor` (no se renuevan a sí mismos). */
interface AlertaAuthApi {
    @POST("api/auth/google")
    suspend fun google(@Body request: GoogleLoginRequest): Response<Envelope<SesionData>>

    /** Bloqueante a propósito: lo llama `TokenRefresher` dentro del interceptor de OkHttp. */
    @POST("api/auth/alerta/refresh")
    fun refresh(@Body request: RefreshRequest): Call<Envelope<SesionData>>

    @POST("api/auth/alerta/logout")
    suspend fun logout(@Header("Authorization") authorization: String, @Body request: LogoutRequest): Response<ResponseBody>
}

/** Endpoints con sesión: van por el cliente con `AuthInterceptor`. */
interface CuentasApi {
    @GET("api/cuentas/yo")
    suspend fun yo(): Response<Envelope<CuentaData>>

    /** Elimina la cuenta propia (backend/docs/cuentas.md, D19): 204; 409 última administradora; 503 se puede reintentar. */
    @DELETE("api/cuentas/yo")
    suspend fun eliminar(): Response<ResponseBody>
}
