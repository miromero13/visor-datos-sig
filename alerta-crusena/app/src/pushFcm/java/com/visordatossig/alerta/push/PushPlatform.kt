package com.visordatossig.alerta.push

import android.content.Context
import com.google.firebase.FirebaseApp
import com.google.firebase.messaging.FirebaseMessaging
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.tasks.await

/**
 * Compilación con `app/google-services.json`: Firebase Cloud Messaging (solo mensajería; sin analítica, D37). La
 * versión sin Firebase está en `src/pushNone`.
 */
object PushPlatform {
    fun tokenSource(context: Context): PushTokenSource = FcmPushTokenSource(context.applicationContext)
}

class FcmPushTokenSource(private val context: Context) : PushTokenSource {
    /** `FirebaseInitProvider` inicializa Firebase con los recursos que genera el plugin de google-services. */
    override val available: Boolean
        get() = FirebaseApp.getApps(context).isNotEmpty()

    override suspend fun token(): String? = try {
        FirebaseMessaging.getInstance().token.await()
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (_: Exception) {
        // Sin Google Play Services, sin red hacia FCM o proyecto mal configurado: el trabajo reintenta más tarde.
        null
    }
}
