package com.visordatossig.alerta

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.ui.AlertaApp
import com.visordatossig.alerta.ui.theme.AlertaTheme
import dagger.hilt.android.AndroidEntryPoint
import javax.inject.Inject

@AndroidEntryPoint
class MainActivity : ComponentActivity() {

    @Inject
    lateinit var notifications: NotificationRouter

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        // Al recrearse (rotación) no se vuelve a abrir el mismo aviso.
        if (savedInstanceState == null) openNotification(intent)
        setContent {
            AlertaTheme {
                AlertaApp()
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        openNotification(intent)
    }

    /**
     * Aviso tocado (PT-28, PT-47): FCM (app en segundo plano) y AlertaNotifications (app abierta) ponen `tipo` e
     * `idIncidente` en los extras. Se quitan después de leerlos.
     */
    private fun openNotification(intent: Intent?) {
        val extras = intent?.extras ?: return
        val target = NotificationTarget.from(extras.getString(NotificationTarget.EXTRA_TIPO), extras.getString(NotificationTarget.EXTRA_ID_INCIDENTE))
            ?: return
        intent.removeExtra(NotificationTarget.EXTRA_TIPO)
        intent.removeExtra(NotificationTarget.EXTRA_ID_INCIDENTE)
        notifications.open(target)
    }
}
