package com.visordatossig.alerta

import android.app.Application
import androidx.hilt.work.HiltWorkerFactory
import androidx.work.Configuration
import com.visordatossig.alerta.cuadrilla.CuadrillaRepository
import com.visordatossig.alerta.offline.OfflineCopyCoordinator
import com.visordatossig.alerta.push.AlertaNotifications
import com.visordatossig.alerta.turno.TurnoController
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import dagger.hilt.android.HiltAndroidApp
import org.maplibre.android.MapLibre
import javax.inject.Inject

@HiltAndroidApp
class AlertaApplication : Application(), Configuration.Provider {

    @Inject
    lateinit var workerFactory: HiltWorkerFactory

    @Inject
    lateinit var offlineCopy: OfflineCopyCoordinator

    @Inject
    lateinit var cuadrillaRepository: CuadrillaRepository

    @Inject
    lateinit var turno: TurnoController

    /** Vive lo que vive el proceso (sigue la sesión para la copia sin conexión del equipo). */
    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onCreate() {
        super.onCreate()
        // MapLibre Native sin clave: los estilos y teselas salen de maps.devhooh.com.
        MapLibre.getInstance(this)
        // Canal de avisos push: solo en compilaciones con FCM (app/google-services.json).
        if (BuildConfig.PUSH_FCM) AlertaNotifications.createChannel(this)
        // Ruteo sin conexión (D43, PT-62): solo las cuentas del equipo descargan la copia; al salir se borra.
        offlineCopy.start(appScope)
        // Si quedaron ejecuciones de cuadrilla en cola sin enviar, las reprograma al abrir la app.
        appScope.launch(Dispatchers.IO) { cuadrillaRepository.scheduleIfPending() }
        // Turno de cuadrilla (S29, D1): termina al borrarse la sesión (cuenta eliminada, sesión rechazada) o sin el rol.
        appScope.launch { turno.observarSesion() }
    }

    override val workManagerConfiguration: Configuration
        get() = Configuration.Builder()
            .setWorkerFactory(workerFactory)
            .build()
}
