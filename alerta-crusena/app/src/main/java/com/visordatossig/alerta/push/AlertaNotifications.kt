package com.visordatossig.alerta.push

import android.Manifest
import android.annotation.SuppressLint
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import com.visordatossig.alerta.MainActivity
import com.visordatossig.alerta.R

/** Canal y avisos del sistema (PT-28, PT-47). Solo se usan cuando la compilación tiene FCM. */
object AlertaNotifications {
    /** El mismo valor que `@string/push_channel_id` (canal por defecto de FCM en `src/pushFcm/AndroidManifest.xml`). */
    const val CHANNEL_ID = "alerta-avisos"
    const val CHANNEL_NAME = "Avisos de Alerta Cruceña"
    const val CHANNEL_DESCRIPTION =
        "Incidentes confirmados cerca de tus lugares guardados, cambios de estado de tus reportes y, para el equipo, " +
            "reportes nuevos para revisar y órdenes asignadas."

    fun createChannel(context: Context) {
        val channel = NotificationChannel(CHANNEL_ID, CHANNEL_NAME, NotificationManager.IMPORTANCE_HIGH).apply {
            description = CHANNEL_DESCRIPTION
        }
        context.getSystemService(NotificationManager::class.java)?.createNotificationChannel(channel)
    }

    /** Android 13+ necesita el permiso en tiempo de ejecución; antes alcanza con que no estén apagados. */
    fun permissionGranted(context: Context): Boolean =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU ||
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    fun enabled(context: Context): Boolean = permissionGranted(context) && NotificationManagerCompat.from(context).areNotificationsEnabled()

    /**
     * Intent que abre el destino del aviso (los mismos extras que pone FCM al tocar un aviso en segundo plano): `tipo`,
     * `idIncidente`, `idOrden` e `idAlerta` ([NotificationTarget.ROUTING_EXTRAS]).
     */
    fun openIntent(context: Context, data: Map<String, String>): Intent =
        Intent(context, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            NotificationTarget.routingExtras(data).forEach { (key, value) -> putExtra(key, value) }
        }

    @SuppressLint("MissingPermission") // enabled() verifica el permiso
    fun show(context: Context, title: String?, body: String?, data: Map<String, String>) {
        if (!enabled(context)) return
        val key = data[NotificationTarget.EXTRA_ID_ORDEN] ?: data[NotificationTarget.EXTRA_ID_INCIDENTE] ?: "${title.orEmpty()}${body.orEmpty()}"
        val pending = PendingIntent.getActivity(
            context,
            key.hashCode(),
            openIntent(context, data),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val notification = NotificationCompat.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setColor(ContextCompat.getColor(context, R.color.sign_green))
            .setContentTitle(title)
            .setContentText(body)
            .setStyle(NotificationCompat.BigTextStyle().bigText(body))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setAutoCancel(true)
            .setContentIntent(pending)
            .build()
        NotificationManagerCompat.from(context).notify(key.hashCode(), notification)
    }
}
