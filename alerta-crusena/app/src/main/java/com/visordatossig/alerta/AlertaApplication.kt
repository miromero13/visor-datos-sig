package com.visordatossig.alerta

import android.app.Application
import androidx.hilt.work.HiltWorkerFactory
import androidx.work.Configuration
import com.visordatossig.alerta.push.AlertaNotifications
import dagger.hilt.android.HiltAndroidApp
import org.maplibre.android.MapLibre
import javax.inject.Inject

@HiltAndroidApp
class AlertaApplication : Application(), Configuration.Provider {

    @Inject
    lateinit var workerFactory: HiltWorkerFactory

    override fun onCreate() {
        super.onCreate()
        // MapLibre Native sin clave: los estilos y teselas salen de maps.devhooh.com.
        MapLibre.getInstance(this)
        // Canal de avisos push: solo en compilaciones con FCM (app/google-services.json).
        if (BuildConfig.PUSH_FCM) AlertaNotifications.createChannel(this)
    }

    override val workManagerConfiguration: Configuration
        get() = Configuration.Builder()
            .setWorkerFactory(workerFactory)
            .build()
}
