package com.visordatossig.alerta.auth

import android.app.Activity
import androidx.credentials.CredentialManager
import androidx.credentials.CustomCredential
import androidx.credentials.GetCredentialRequest
import androidx.credentials.exceptions.GetCredentialCancellationException
import androidx.credentials.exceptions.GetCredentialException
import androidx.credentials.exceptions.NoCredentialException
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential
import com.google.android.libraries.identity.googleid.GoogleIdTokenParsingException
import com.visordatossig.alerta.config.AppConfig

sealed interface GoogleTokenResult {
    data class Token(val idToken: String) : GoogleTokenResult
    data object Cancelled : GoogleTokenResult
    data object NotConfigured : GoogleTokenResult
    data object NoAccount : GoogleTokenResult
    data object Failed : GoogleTokenResult
}

object GoogleMessages {
    const val NOT_CONFIGURED = "Inicio con Google no configurado"
    const val NO_ACCOUNT = "No encontramos una cuenta de Google en este teléfono. Agregala desde Ajustes y volvé a intentar."
    const val FAILED = "No pudimos iniciar sesión con Google. Volvé a intentar."
}

/** Obtiene el ID token de Google; necesita la actividad visible para mostrar el selector de cuentas. */
fun interface GoogleIdTokenProvider {
    suspend fun idToken(activity: Activity): GoogleTokenResult
}

/** Credential Manager con "Iniciar sesión con Google"; la audiencia del token es el ID de cliente web. */
class CredentialManagerGoogleIdTokenProvider(private val config: AppConfig) : GoogleIdTokenProvider {

    override suspend fun idToken(activity: Activity): GoogleTokenResult {
        val clientId = config.googleWebClientId?.takeIf { it.isNotBlank() } ?: return GoogleTokenResult.NotConfigured
        val request = GetCredentialRequest.Builder()
            .addCredentialOption(GetSignInWithGoogleOption.Builder(clientId).build())
            .build()
        return try {
            val credential = CredentialManager.create(activity).getCredential(activity, request).credential
            if (credential is CustomCredential && credential.type == GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL) {
                GoogleTokenResult.Token(GoogleIdTokenCredential.createFrom(credential.data).idToken)
            } else {
                GoogleTokenResult.Failed
            }
        } catch (_: GetCredentialCancellationException) {
            GoogleTokenResult.Cancelled
        } catch (_: NoCredentialException) {
            GoogleTokenResult.NoAccount
        } catch (_: GetCredentialException) {
            GoogleTokenResult.Failed
        } catch (_: GoogleIdTokenParsingException) {
            GoogleTokenResult.Failed
        }
    }
}
