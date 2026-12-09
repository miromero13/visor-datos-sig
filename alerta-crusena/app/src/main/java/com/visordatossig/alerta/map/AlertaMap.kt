package com.visordatossig.alerta.map

import android.os.Bundle
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import org.maplibre.android.camera.CameraPosition
import org.maplibre.android.geometry.LatLng
import org.maplibre.android.maps.MapView
import org.maplibre.android.maps.Style

/**
 * MapLibre Native con el estilo de maps.devhooh.com. La atribución de MapLibre (botón «i») se reemplaza por un texto
 * siempre visible con «© OpenStreetMap contributors» y «© OpenMapTiles».
 */
@Composable
fun AlertaMap(styleUrl: String, modifier: Modifier = Modifier, attributionPadding: Modifier = Modifier) {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var failed by remember { mutableStateOf(false) }
    val mapView = remember {
        MapView(context).apply {
            onCreate(Bundle())
            addOnDidFailLoadingMapListener { failed = true }
            addOnDidFinishLoadingStyleListener { failed = false }
            getMapAsync { map ->
                map.uiSettings.isAttributionEnabled = false
                map.uiSettings.isLogoEnabled = false
                map.uiSettings.isRotateGesturesEnabled = false
                map.cameraPosition = CameraPosition.Builder()
                    .target(LatLng(MapDefaults.START_LATITUDE, MapDefaults.START_LONGITUDE))
                    .zoom(MapDefaults.START_ZOOM)
                    .build()
                if (MapDefaults.isAllowedStyle(styleUrl)) map.setStyle(Style.Builder().fromUri(styleUrl)) else failed = true
            }
        }
    }

    DisposableEffect(lifecycle, mapView) {
        val observer = LifecycleEventObserver { _, event ->
            when (event) {
                Lifecycle.Event.ON_START -> mapView.onStart()
                Lifecycle.Event.ON_RESUME -> mapView.onResume()
                Lifecycle.Event.ON_PAUSE -> mapView.onPause()
                Lifecycle.Event.ON_STOP -> mapView.onStop()
                else -> Unit
            }
        }
        lifecycle.addObserver(observer)
        onDispose {
            lifecycle.removeObserver(observer)
            mapView.onPause()
            mapView.onStop()
            mapView.onDestroy()
        }
    }

    Box(modifier) {
        AndroidView(factory = { mapView }, modifier = Modifier.fillMaxSize())
        if (failed) {
            Surface(
                modifier = Modifier.align(Alignment.Center).padding(24.dp),
                shape = MaterialTheme.shapes.medium,
                tonalElevation = 2.dp,
            ) {
                Text(
                    "No pudimos cargar el mapa. Revisá tu conexión y volvé a abrir la app.",
                    modifier = Modifier.padding(16.dp),
                    style = MaterialTheme.typography.bodyMedium,
                )
            }
        }
        Text(
            MapDefaults.ATTRIBUTION,
            modifier = attributionPadding
                .align(Alignment.BottomStart)
                .padding(6.dp)
                .background(Color.White.copy(alpha = 0.85f), MaterialTheme.shapes.extraSmall)
                .padding(horizontal = 6.dp, vertical = 2.dp)
                .semantics { contentDescription = "Datos del mapa: OpenStreetMap contributors y OpenMapTiles" },
            style = MaterialTheme.typography.labelSmall,
            color = Color(0xFF111511),
        )
    }
}
