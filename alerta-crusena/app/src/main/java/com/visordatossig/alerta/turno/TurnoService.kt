package com.visordatossig.alerta.turno

import android.Manifest
import android.annotation.SuppressLint
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.location.Location
import android.os.Build
import android.os.IBinder
import android.os.Looper
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import com.google.android.gms.location.LocationCallback
import com.google.android.gms.location.LocationRequest
import com.google.android.gms.location.LocationResult
import com.google.android.gms.location.LocationServices
import com.google.android.gms.location.Priority
import com.visordatossig.alerta.MainActivity
import com.visordatossig.alerta.R
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.launch
import java.time.Instant
import javax.inject.Inject

/**
 * Servicio en primer plano de tipo `location` del turno de cuadrilla (S29, D1). Se inicia con la app a la vista
 * («Iniciar turno» o al volver a abrirla con un turno guardado), así que alcanza con la ubicación «mientras se usa la app»:
 * nunca se pide `ACCESS_BACKGROUND_LOCATION`. Sigue con la pantalla apagada y muestra la notificación fija
 * «Compartiendo ubicación del turno» con la acción «Terminar turno». La lógica (cada 15 s, sin conexión, 401/403, `fin`)
 * está en [TurnoController].
 */
@AndroidEntryPoint
class TurnoService : Service() {

    @Inject
    lateinit var turno: TurnoController

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var bucle: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        crearCanal(this)
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACCION_TERMINAR) {
            // terminar() detiene este servicio antes de mandar el `fin`: corre en un alcance del proceso, no en [scope].
            procesoScope.launch { turno.terminar() }
            return START_NOT_STICKY
        }
        // Primero el aviso: después de startForegroundService el sistema exige startForeground en pocos segundos.
        val enPrimerPlano = runCatching {
            ServiceCompat.startForeground(
                this,
                NOTIFICACION_ID,
                notificacion(this),
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) ServiceInfo.FOREGROUND_SERVICE_TYPE_LOCATION else 0,
            )
        }.isSuccess
        // Sin permiso, o reiniciado por el sistema sin poder volver al primer plano (Android 14+): el turno sigue guardado y
        // se restaura al abrir la app.
        if (!enPrimerPlano || !turno.estado.value.activo || !tienePermisoPreciso(this)) {
            detenerServicio()
            return START_NOT_STICKY
        }
        if (bucle?.isActive != true) {
            bucle = scope.launch {
                turno.correr(applicationContext.puntosDelTurno())
                detenerServicio()
            }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    private fun detenerServicio() {
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    companion object {
        const val CANAL_ID = "alerta-turno"
        const val NOTIFICACION_ID = 4_711
        const val ACCION_TERMINAR = "com.visordatossig.alerta.turno.TERMINAR"

        /** Vive lo que vive el proceso: el `fin` de la notificación no se corta al detenerse el servicio. */
        private val procesoScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

        fun tienePermisoPreciso(context: Context): Boolean =
            ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED

        fun crearCanal(context: Context) {
            val canal = NotificationChannel(CANAL_ID, TurnoTextos.CANAL_NOMBRE, NotificationManager.IMPORTANCE_LOW).apply {
                description = TurnoTextos.CANAL_DESCRIPCION
                setShowBadge(false)
            }
            context.getSystemService(NotificationManager::class.java)?.createNotificationChannel(canal)
        }

        fun notificacion(context: Context): android.app.Notification {
            val abrir = PendingIntent.getActivity(
                context,
                NOTIFICACION_ID,
                Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
            val terminar = PendingIntent.getService(
                context,
                NOTIFICACION_ID + 1,
                Intent(context, TurnoService::class.java).setAction(ACCION_TERMINAR),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
            return NotificationCompat.Builder(context, CANAL_ID)
                .setSmallIcon(R.drawable.ic_notification)
                .setColor(ContextCompat.getColor(context, R.color.sign_green))
                .setContentTitle(TurnoTextos.NOTIFICACION_TITULO)
                .setContentText(TurnoTextos.NOTIFICACION_TEXTO)
                .setStyle(NotificationCompat.BigTextStyle().bigText(TurnoTextos.NOTIFICACION_TEXTO))
                .setOngoing(true)
                .setOnlyAlertOnce(true)
                .setCategory(NotificationCompat.CATEGORY_SERVICE)
                .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
                .setContentIntent(abrir)
                .addAction(0, TurnoTextos.TERMINAR, terminar)
                .build()
        }
    }
}

/** Arranca y detiene [TurnoService]. Desde segundo plano Android 12+ no deja iniciarlo: el turno se restaura al abrir la app. */
class AndroidTurnoServicio(private val context: Context) : TurnoServicio {
    override fun iniciar() {
        runCatching { ContextCompat.startForegroundService(context, Intent(context, TurnoService::class.java)) }
    }

    override fun detener() {
        context.stopService(Intent(context, TurnoService::class.java))
    }
}

/**
 * Posiciones del GPS para el turno con el proveedor de la app (FusedLocationProvider, alta precisión) cada
 * [TurnoController.INTERVALO_MS]. Sin permiso el flujo termina sin posiciones.
 */
@SuppressLint("MissingPermission") // se verifica con tienePermisoPreciso()
fun Context.puntosDelTurno(intervalMs: Long = TurnoController.INTERVALO_MS): Flow<PuntoTurno> = callbackFlow {
    if (!TurnoService.tienePermisoPreciso(this@puntosDelTurno)) {
        close()
        return@callbackFlow
    }
    val client = LocationServices.getFusedLocationProviderClient(this@puntosDelTurno)
    val request = LocationRequest.Builder(Priority.PRIORITY_HIGH_ACCURACY, intervalMs)
        .setMinUpdateIntervalMillis(intervalMs / 3)
        .setWaitForAccurateLocation(false)
        .build()
    val callback = object : LocationCallback() {
        override fun onLocationResult(result: LocationResult) {
            result.lastLocation?.let { trySend(it.aPunto()) }
        }
    }
    client.requestLocationUpdates(request, callback, Looper.getMainLooper())
    awaitClose { client.removeLocationUpdates(callback) }
}

private fun Location.aPunto() = PuntoTurno(
    lat = latitude,
    lon = longitude,
    precisionM = if (hasAccuracy()) accuracy.toDouble() else null,
    rumboGrados = if (hasBearing()) bearing.toDouble() else null,
    velocidadMs = if (hasSpeed()) speed.toDouble() else null,
    tomadoEn = Instant.ofEpochMilli(time),
)
