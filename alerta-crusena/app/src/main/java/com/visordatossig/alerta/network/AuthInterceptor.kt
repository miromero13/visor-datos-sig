package com.visordatossig.alerta.network

import com.visordatossig.alerta.session.SessionStore
import okhttp3.Interceptor
import okhttp3.Request
import okhttp3.Response
import java.time.Clock
import java.time.Duration

/**
 * Agrega `Authorization: Bearer` a las solicitudes de la API. Renueva antes de enviar si el token vence dentro de
 * [margin], y después de un 401 renueva una vez y reintenta. Si la renovación es rechazada, la sesión ya se borró
 * y se devuelve la respuesta original.
 */
class AuthInterceptor(
    private val store: SessionStore,
    private val refresher: TokenRefresher,
    private val clock: Clock = Clock.systemUTC(),
    private val margin: Duration = Duration.ofSeconds(30),
) : Interceptor {

    override fun intercept(chain: Interceptor.Chain): Response {
        val request = chain.request()
        var session = store.current() ?: return chain.proceed(request)
        if (session.expiresWithin(clock, margin)) {
            when (val outcome = refresher.refresh(session.accessToken)) {
                is RefreshOutcome.Refreshed -> session = outcome.session
                RefreshOutcome.Rejected -> return chain.proceed(request)
                RefreshOutcome.Unavailable -> Unit
            }
        }
        val response = chain.proceed(request.withBearer(session.accessToken))
        if (response.code != 401) return response
        val outcome = refresher.refresh(session.accessToken)
        if (outcome !is RefreshOutcome.Refreshed) return response
        response.close()
        return chain.proceed(request.withBearer(outcome.session.accessToken))
    }

    private fun Request.withBearer(token: String): Request =
        newBuilder().header("Authorization", "Bearer $token").build()
}
