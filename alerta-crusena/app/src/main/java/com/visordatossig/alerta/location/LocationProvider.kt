package com.visordatossig.alerta.location

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import androidx.core.content.ContextCompat
import com.google.android.gms.location.LocationServices
import com.google.android.gms.location.Priority
import com.google.android.gms.tasks.CancellationTokenSource
import com.visordatossig.alerta.route.LatLon
import kotlinx.coroutines.tasks.await

/** Ubicación actual del teléfono; null sin permiso, con el GPS apagado o si no hay una posición. */
fun interface LocationProvider {
    suspend fun current(): LatLon?
}

val LOCATION_PERMISSIONS = arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION)

fun Context.hasLocationPermission(): Boolean =
    LOCATION_PERMISSIONS.any { ContextCompat.checkSelfPermission(this, it) == PackageManager.PERMISSION_GRANTED }

class FusedLocationProvider(private val context: Context) : LocationProvider {
    @SuppressLint("MissingPermission") // se verifica con hasLocationPermission()
    override suspend fun current(): LatLon? {
        if (!context.hasLocationPermission()) return null
        val client = LocationServices.getFusedLocationProviderClient(context)
        val token = CancellationTokenSource()
        return try {
            val location = client.getCurrentLocation(Priority.PRIORITY_HIGH_ACCURACY, token.token).await()
                ?: client.lastLocation.await()
            location?.let { LatLon(it.latitude, it.longitude) }
        } catch (_: Exception) {
            null
        } finally {
            token.cancel()
        }
    }
}
