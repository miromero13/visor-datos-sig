package com.visordatossig.alerta.location

import android.annotation.SuppressLint
import android.content.Context
import android.location.Location
import android.os.Looper
import com.google.android.gms.location.LocationCallback
import com.google.android.gms.location.LocationRequest
import com.google.android.gms.location.LocationResult
import com.google.android.gms.location.LocationServices
import com.google.android.gms.location.Priority
import com.visordatossig.alerta.nav.Fix
import com.visordatossig.alerta.route.LatLon
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow

/**
 * Posiciones continuas para el viaje (S26), con el mismo proveedor de la app ([FusedLocationProvider], alta precisión).
 * Sin permiso de ubicación el flujo termina sin posiciones. Se deja de pedir al cancelar la recolección.
 */
@SuppressLint("MissingPermission") // se verifica con hasLocationPermission()
fun Context.navigationFixes(intervalMs: Long = 1_000): Flow<Fix> = callbackFlow {
    if (!hasLocationPermission()) {
        close()
        return@callbackFlow
    }
    val client = LocationServices.getFusedLocationProviderClient(this@navigationFixes)
    val request = LocationRequest.Builder(Priority.PRIORITY_HIGH_ACCURACY, intervalMs)
        .setMinUpdateIntervalMillis(intervalMs / 2)
        .setWaitForAccurateLocation(false)
        .build()
    val callback = object : LocationCallback() {
        override fun onLocationResult(result: LocationResult) {
            result.locations.forEach { trySend(it.toFix()) }
        }
    }
    client.requestLocationUpdates(request, callback, Looper.getMainLooper())
    awaitClose { client.removeLocationUpdates(callback) }
}

/** El tiempo es el del reloj monótono del sistema (no cambia si se ajusta la hora). */
private fun Location.toFix(): Fix = Fix(
    point = LatLon(latitude, longitude),
    timeMs = elapsedRealtimeNanos / 1_000_000,
    speedMps = if (hasSpeed()) speed.toDouble() else null,
    bearingDeg = if (hasBearing()) bearing.toDouble() else null,
    accuracyM = if (hasAccuracy()) accuracy.toDouble() else null,
)
