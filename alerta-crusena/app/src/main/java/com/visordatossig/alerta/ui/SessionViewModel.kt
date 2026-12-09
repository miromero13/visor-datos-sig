package com.visordatossig.alerta.ui

import android.app.Activity
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.auth.AuthMessages
import com.visordatossig.alerta.auth.AuthRepository
import com.visordatossig.alerta.auth.AuthResult
import com.visordatossig.alerta.auth.FailureKind
import com.visordatossig.alerta.auth.GoogleIdTokenProvider
import com.visordatossig.alerta.auth.GoogleMessages
import com.visordatossig.alerta.auth.GoogleTokenResult
import com.visordatossig.alerta.config.AppConfig
import com.visordatossig.alerta.network.Cuenta
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.PushRegistrar
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.modesFor
import com.visordatossig.alerta.session.SessionStore
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch
import javax.inject.Inject

sealed interface AppState {
    data object Loading : AppState
    data class SignedOut(val message: String? = null, val signingIn: Boolean = false) : AppState
    data class SignedIn(val cuenta: Cuenta, val modes: List<Mode>, val notice: String? = null) : AppState
    /** Hay sesión guardada pero no se pudo leer la cuenta (sin red, API caída) y no hay copia local. */
    data class Unavailable(val message: String) : AppState
}

@HiltViewModel
class SessionViewModel @Inject constructor(
    private val repository: AuthRepository,
    private val googleIdTokens: GoogleIdTokenProvider,
    private val store: SessionStore,
    val config: AppConfig,
    /** Avisos push (PT-28): registro del teléfono con sesión; sin Firebase no hace nada. */
    val push: PushRegistrar,
    /** Aviso tocado pendiente de abrir (lo consume el modo que corresponde). */
    val notifications: NotificationRouter,
) : ViewModel() {

    private val _state = MutableStateFlow<AppState>(if (repository.hasSession) AppState.Loading else AppState.SignedOut())
    val state: StateFlow<AppState> = _state.asStateFlow()

    init {
        if (repository.hasSession) loadAccount()
        viewModelScope.launch {
            // La sesión se borra sola cuando la API rechaza la renovación (otro dispositivo, suspensión, vencida).
            store.session.drop(1).collect { session ->
                if (session == null && (_state.value is AppState.SignedIn || _state.value is AppState.Unavailable)) _state.value = AppState.SignedOut(AuthMessages.SESSION_EXPIRED)
            }
        }
    }

    fun loadAccount() {
        _state.value = AppState.Loading
        viewModelScope.launch { _state.value = stateOf(repository.currentAccount()) }
    }

    fun signIn(activity: Activity) {
        _state.value = AppState.SignedOut(signingIn = true)
        viewModelScope.launch {
            _state.value = when (val token = googleIdTokens.idToken(activity)) {
                is GoogleTokenResult.Token -> stateOf(repository.signInWithGoogle(token.idToken))
                GoogleTokenResult.Cancelled -> AppState.SignedOut()
                GoogleTokenResult.NotConfigured -> AppState.SignedOut(GoogleMessages.NOT_CONFIGURED)
                GoogleTokenResult.NoAccount -> AppState.SignedOut(GoogleMessages.NO_ACCOUNT)
                GoogleTokenResult.Failed -> AppState.SignedOut(GoogleMessages.FAILED)
            }
        }
    }

    fun signOut() {
        _state.value = AppState.SignedOut()
        viewModelScope.launch { repository.signOut() }
    }

    private fun stateOf(result: AuthResult): AppState = when (result) {
        is AuthResult.Success -> signedIn(AppState.SignedIn(result.cuenta, modesFor(result.cuenta.roles)))
        is AuthResult.Offline -> signedIn(AppState.SignedIn(result.cuenta, modesFor(result.cuenta.roles), result.message))
        is AuthResult.Failure ->
            if (result.kind in RETRYABLE && repository.hasSession) AppState.Unavailable(result.message) else AppState.SignedOut(result.message)
    }

    /** Con sesión, el teléfono se registra para avisos en segundo plano (WorkManager, con red y reintentos). */
    private fun signedIn(state: AppState.SignedIn): AppState.SignedIn {
        push.scheduleSync()
        return state
    }

    private companion object {
        val RETRYABLE = setOf(FailureKind.Network, FailureKind.Server)
    }
}
