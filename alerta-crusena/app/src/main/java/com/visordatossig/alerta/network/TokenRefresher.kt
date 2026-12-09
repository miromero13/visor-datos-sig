package com.visordatossig.alerta.network

import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.session.SessionStore
import java.io.IOException

sealed interface RefreshOutcome {
    data class Refreshed(val session: ApiSession) : RefreshOutcome
    /** La API rechazó la renovación (401/403): la sesión se borró y hay que volver a ingresar. */
    data object Rejected : RefreshOutcome
    /** Sin red o error del servidor: la sesión se conserva. */
    data object Unavailable : RefreshOutcome
}

/**
 * Renueva la sesión con `POST /api/auth/alerta/refresh` (`{ "refreshToken" }`). Una renovación a la vez: si otro
 * hilo ya la renovó (el token de acceso cambió), devuelve esa sesión sin volver a llamar a la API.
 */
class TokenRefresher(
    private val authApi: AlertaAuthApi,
    private val store: SessionStore,
) {
    private val lock = Any()

    fun refresh(staleAccessToken: String): RefreshOutcome = synchronized(lock) {
        val current = store.current() ?: return RefreshOutcome.Rejected
        if (current.accessToken != staleAccessToken) return RefreshOutcome.Refreshed(current)
        val response = try {
            authApi.refresh(RefreshRequest(current.refreshToken)).execute()
        } catch (_: IOException) {
            return RefreshOutcome.Unavailable
        } catch (_: RuntimeException) {
            // Respuesta 200 que no se pudo leer: igual que un error del servidor.
            return RefreshOutcome.Unavailable
        }
        val body = response.body()
        when {
            response.isSuccessful && body != null -> {
                val renewed = ApiSession(body.data.accessToken, body.data.refreshToken, body.data.expiresAt, body.data.cuenta)
                store.save(renewed)
                RefreshOutcome.Refreshed(renewed)
            }
            response.code() == 401 || response.code() == 403 -> {
                store.clear()
                RefreshOutcome.Rejected
            }
            else -> RefreshOutcome.Unavailable
        }
    }
}
