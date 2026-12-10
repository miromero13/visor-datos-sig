package com.visordatossig.alerta

import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.settings.TemaViewModel
import com.visordatossig.alerta.turno.TurnoController
import com.visordatossig.alerta.ui.AlertaApp
import com.visordatossig.alerta.ui.theme.AlertaTheme
import dagger.hilt.android.AndroidEntryPoint
import javax.inject.Inject

@AndroidEntryPoint
class MainActivity : ComponentActivity() {

    @Inject
    lateinit var notifications: NotificationRouter

    @Inject
    lateinit var turno: TurnoController

    private val tema: TemaViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        // Al recrearse (rotación) no se vuelve a abrir el mismo aviso.
        if (savedInstanceState == null) openNotification(intent)
        setContent {
            // S22: el tema elegido (o el del sistema) vale para toda la app, también para los íconos de las barras.
            val preferencia by tema.tema.collectAsStateWithLifecycle()
            val oscuro = preferencia.esOscuro(isSystemInDarkTheme())
            DisposableEffect(oscuro) {
                enableEdgeToEdge(
                    statusBarStyle = SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT) { oscuro },
                    navigationBarStyle = SystemBarStyle.auto(LIGHT_SCRIM, DARK_SCRIM) { oscuro },
                )
                onDispose {}
            }
            AlertaTheme(tema = preferencia, onTemaChange = tema::elegir) {
                AlertaApp()
            }
        }
    }

    /**
     * Con la app a la vista: si había un turno de cuadrilla guardado (el proceso murió o el sistema no pudo reiniciar el
     * servicio) vuelve a levantar el servicio y su notificación (S29, D1).
     */
    override fun onStart() {
        super.onStart()
        turno.restaurar()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        openNotification(intent)
    }

    /**
     * Aviso tocado (PT-28, PT-47, S28): FCM (app en segundo plano) y AlertaNotifications (app abierta) ponen `tipo` y
     * `idIncidente`, `idOrden` o `idAlerta` en los extras. Se quitan después de leerlos.
     */
    private fun openNotification(intent: Intent?) {
        val extras = intent?.extras ?: return
        val data = NotificationTarget.ROUTING_EXTRAS.associateWith { extras.getString(it) }
        val target = NotificationTarget.from(data) ?: return
        NotificationTarget.ROUTING_EXTRAS.forEach(intent::removeExtra)
        notifications.open(target)
    }

    private companion object {
        /** Los mismos velos que usa `enableEdgeToEdge` por defecto en la barra de navegación de 3 botones. */
        val LIGHT_SCRIM = Color.argb(0xe6, 0xFF, 0xFF, 0xFF)
        val DARK_SCRIM = Color.argb(0x80, 0x1b, 0x1b, 0x1b)
    }
}
