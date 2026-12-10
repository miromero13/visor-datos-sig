package com.visordatossig.alerta.auth

import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.Cuenta
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.GoogleLoginRequest
import com.visordatossig.alerta.network.LogoutRequest
import com.visordatossig.alerta.network.ProblemDetails
import com.visordatossig.alerta.network.RefreshRequest
import com.visordatossig.alerta.push.PushUnregistration
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.session.SessionStore
import com.visordatossig.alerta.turno.CierreDeTurno
import kotlinx.serialization.json.Json
import retrofit2.Response
import java.io.IOException

enum class FailureKind { Unauthorized, Forbidden, Network, Server }

sealed interface AuthResult {
    data class Success(val cuenta: Cuenta) : AuthResult
    /** Sin red o error del servidor, con sesión guardada: se muestra la última copia de la cuenta. */
    data class Offline(val cuenta: Cuenta, val message: String) : AuthResult
    data class Failure(val kind: FailureKind, val message: String) : AuthResult
}

/** Resultado de «Eliminar mi cuenta» (`DELETE /api/cuentas/yo`). */
sealed interface AccountDeletion {
    data object Deleted : AccountDeletion
    /** La cuenta sigue activa y la sesión también: [message] es el de la API (409, 503) o el de la red. */
    data class Failed(val message: String) : AccountDeletion
}

object AccountDeletionMessages {
    const val MENU = "Eliminar mi cuenta"
    const val CONFIRM =
        "Se borran tus lugares guardados y tus dispositivos, y se quitan tus roles. Tus reportes se conservan sin tu nombre " +
            "ni tu cuenta. No se puede deshacer."
    const val CONFIRM_BUTTON = "Sí, eliminar mi cuenta"
    const val DELETED = "Tu cuenta fue eliminada."
    const val FAILED = "No pudimos eliminar tu cuenta. Volvé a intentar en unos minutos."
}

object AuthMessages {
    const val NETWORK = "No pudimos conectar con Alerta Cruceña. Revisá tu conexión y volvé a intentar."
    const val SERVER = "Alerta Cruceña no responde ahora. Volvé a intentar en unos minutos."
    const val SESSION_EXPIRED = "Tu sesión venció. Ingresá de nuevo."
    const val SUSPENDED = "Tu cuenta de Alerta Cruceña está suspendida."
    const val OFFLINE_CACHED = "Sin conexión: mostramos los datos guardados de tu cuenta."
}

/**
 * Sesión de Alerta Cruceña: canjea el ID token de Google en `POST /api/auth/google`, lee la cuenta y sus roles en
 * `GET /api/cuentas/yo` y cierra la sesión en `POST /api/auth/alerta/logout`. El servidor es la autoridad de los
 * roles; la copia guardada solo sirve para arrancar sin red.
 */
class AuthRepository(
    private val authApi: AlertaAuthApi,
    private val cuentasApi: CuentasApi,
    private val store: SessionStore,
    private val json: Json,
    private val push: PushUnregistration = PushUnregistration { null },
    /** Turno de cuadrilla con GPS (S29, D1): se termina con `turno: "fin"` antes de borrar la sesión. */
    private val turno: CierreDeTurno = CierreDeTurno { },
) {
    val hasSession: Boolean get() = store.current() != null

    suspend fun signInWithGoogle(idToken: String): AuthResult {
        val response = try {
            authApi.google(GoogleLoginRequest(idToken = idToken, rememberMe = true))
        } catch (_: IOException) {
            return AuthResult.Failure(FailureKind.Network, AuthMessages.NETWORK)
        }
        val body = response.body()
        if (response.isSuccessful && body != null) {
            store.save(ApiSession(body.data.accessToken, body.data.refreshToken, body.data.expiresAt, body.data.cuenta))
            return AuthResult.Success(body.data.cuenta)
        }
        return failureOf(response)
    }

    /** Cuenta y roles actuales. Un 401 que el interceptor no pudo renovar, o un 403, borran la sesión. */
    suspend fun currentAccount(): AuthResult {
        val session = store.current() ?: return AuthResult.Failure(FailureKind.Unauthorized, AuthMessages.SESSION_EXPIRED)
        val response = try {
            cuentasApi.yo()
        } catch (_: IOException) {
            return offlineOr(FailureKind.Network, AuthMessages.NETWORK)
        }
        val body = response.body()
        if (response.isSuccessful && body != null) {
            store.current()?.let { latest -> store.save(latest.copy(cuenta = body.data.cuenta)) }
            return AuthResult.Success(body.data.cuenta)
        }
        return when (response.code()) {
            401, 403 -> {
                store.clear()
                failureOf(response)
            }
            else -> offlineOr(FailureKind.Server, problemDetail(response) ?: AuthMessages.SERVER, session)
        }
    }

    /**
     * Da de baja el dispositivo push (`DELETE /api/push/dispositivos/{id}`, con la sesión todavía vigente) y revoca la
     * sesión en la API si se puede; la sesión local se borra siempre. El id del dispositivo también viaja al logout
     * (`idDispositivo`) por si el DELETE no llegó; una API que no lo lee lo ignora.
     */
    suspend fun signOut() {
        turno.alCerrarSesion()
        val deviceId = push.unregisterForLogout()
        val session = store.current()
        store.clear()
        if (session == null) return
        try {
            authApi.logout("Bearer ${session.accessToken}", LogoutRequest(session.refreshToken, deviceId)).body()?.close()
        } catch (_: IOException) {
            // Sin red: el token de acceso vence solo y el de renovación ya no está en el teléfono.
        }
    }

    /**
     * Elimina la cuenta en la API (Play exige poder hacerlo desde la app; también desde `https://alerta.devhooh.com/panel`).
     * La API borra lugares, dispositivos y suscripciones, deja los reportes anónimos y revoca todas las sesiones; recién
     * con el 204 el teléfono borra la sesión y olvida su dispositivo push (sin otra llamada: ya no existe). Si falla, no
     * se toca nada local.
     */
    suspend fun deleteAccount(): AccountDeletion {
        val response = try {
            cuentasApi.eliminar()
        } catch (_: IOException) {
            return AccountDeletion.Failed(AuthMessages.NETWORK)
        }
        if (!response.isSuccessful) return AccountDeletion.Failed(problemDetail(response) ?: AccountDeletionMessages.FAILED)
        response.body()?.close()
        store.clear()
        push.unregisterForLogout()
        return AccountDeletion.Deleted
    }

    private fun offlineOr(kind: FailureKind, message: String, session: ApiSession? = store.current()): AuthResult {
        val cached = session?.cuenta
        return if (cached != null) AuthResult.Offline(cached, if (kind == FailureKind.Network) AuthMessages.OFFLINE_CACHED else message)
        else AuthResult.Failure(kind, message)
    }

    private fun failureOf(response: Response<*>): AuthResult.Failure {
        val detail = problemDetail(response)
        return when (response.code()) {
            401 -> AuthResult.Failure(FailureKind.Unauthorized, detail ?: AuthMessages.SESSION_EXPIRED)
            403 -> AuthResult.Failure(FailureKind.Forbidden, detail ?: AuthMessages.SUSPENDED)
            else -> AuthResult.Failure(FailureKind.Server, detail ?: AuthMessages.SERVER)
        }
    }

    private fun problemDetail(response: Response<*>): String? = runCatching {
        response.errorBody()?.string()?.takeIf { it.isNotBlank() }?.let {
            json.decodeFromString(ProblemDetails.serializer(), it).detail?.takeIf(String::isNotBlank)
        }
    }.getOrNull()
}
