package com.visordatossig.alerta.map

import android.graphics.Color as AndroidColor
import android.graphics.PointF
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.visordatossig.alerta.route.LatLon
import androidx.compose.ui.graphics.toArgb
import com.visordatossig.alerta.ui.components.CategoriaColores
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import com.visordatossig.alerta.ui.theme.Radar
import com.visordatossig.alerta.ui.theme.Turno
import org.maplibre.android.camera.CameraPosition
import org.maplibre.android.camera.CameraUpdateFactory
import org.maplibre.android.geometry.LatLng
import org.maplibre.android.geometry.LatLngBounds
import org.maplibre.android.maps.MapLibreMap
import org.maplibre.android.maps.MapView
import org.maplibre.android.maps.Style
import org.maplibre.android.style.expressions.Expression
import org.maplibre.android.style.layers.CircleLayer
import org.maplibre.android.style.layers.LineLayer
import org.maplibre.android.style.layers.Property
import org.maplibre.android.style.layers.PropertyFactory
import org.maplibre.android.style.sources.GeoJsonSource
import org.maplibre.geojson.Feature
import org.maplibre.geojson.FeatureCollection
import org.maplibre.geojson.LineString
import org.maplibre.geojson.Point

/** Lo que se dibuja sobre el mapa base: incidentes validados (D24), la ruta segura y el incidente elegido. */
data class MapOverlays(
    val incidents: List<PublicIncident> = emptyList(),
    val route: List<LatLon> = emptyList(),
    /** Incidente elegido en el panel o en el mapa: se resalta con un anillo del color de acento. */
    val selectedId: String? = null,
)

/** Pedido de mover la cámara; [id] distinto = otro pedido aunque el destino sea el mismo. */
sealed interface MapFocus {
    val id: Long
    data class Point(val point: LatLon, val zoom: Double, override val id: Long = System.nanoTime()) : MapFocus
    data class Bounds(val points: List<LatLon>, override val id: Long = System.nanoTime()) : MapFocus
}

data class MapCamera(val center: LatLon, val zoom: Double)

private const val SOURCE_INCIDENTS = "alerta-incidentes"
private const val LAYER_INCIDENTS = "alerta-incidentes-capa"
private const val LAYER_SELECTED = "alerta-incidente-elegido"
private const val SOURCE_ROUTE = "alerta-ruta"
private const val LAYER_ROUTE_CASING = "alerta-ruta-borde"
private const val LAYER_ROUTE = "alerta-ruta-capa"

/**
 * MapLibre Native con el estilo de maps.devhooh.com. La atribución de MapLibre (botón «i») se reemplaza por un texto
 * siempre visible con «© OpenStreetMap contributors» y «© OpenMapTiles». [onCameraIdle] informa la caja visible y el
 * centro cuando la cámara se detiene; [onIncidentClick] el incidente tocado.
 */
@Composable
fun AlertaMap(
    styleUrl: String,
    modifier: Modifier = Modifier,
    attributionPadding: Modifier = Modifier,
    initialCamera: MapCamera? = null,
    overlays: MapOverlays = MapOverlays(),
    focus: MapFocus? = null,
    onCameraIdle: ((BBox, MapCamera) -> Unit)? = null,
    onIncidentClick: ((PublicIncident) -> Unit)? = null,
    onUserCameraIdle: ((MapCamera) -> Unit)? = null,
    /** Un toque en el mapa que no cayó sobre un incidente (por ejemplo, «Tocar el mapa» del reporte). */
    onMapClick: ((LatLon) -> Unit)? = null,
) {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var failed by remember { mutableStateOf(false) }
    var map by remember { mutableStateOf<MapLibreMap?>(null) }
    var style by remember { mutableStateOf<Style?>(null) }
    val idle by rememberUpdatedState(onCameraIdle)
    val click by rememberUpdatedState(onIncidentClick)
    val userIdle by rememberUpdatedState(onUserCameraIdle)
    val mapClick by rememberUpdatedState(onMapClick)
    val currentOverlays by rememberUpdatedState(overlays)
    val mapView = remember {
        MapView(context).apply {
            onCreate(Bundle())
            addOnDidFailLoadingMapListener { failed = true }
            addOnDidFinishLoadingStyleListener { failed = false }
            getMapAsync { m ->
                m.uiSettings.isAttributionEnabled = false
                m.uiSettings.isLogoEnabled = false
                m.uiSettings.isRotateGesturesEnabled = false
                m.cameraPosition = CameraPosition.Builder()
                    .target(LatLng(initialCamera?.center?.lat ?: MapDefaults.START_LATITUDE, initialCamera?.center?.lon ?: MapDefaults.START_LONGITUDE))
                    .zoom(initialCamera?.zoom ?: MapDefaults.START_ZOOM)
                    .build()
                // Solo un gesto de la persona cuenta como «ajustar el punto» (nunca la cámara inicial ni un pedido de la app).
                var movedByUser = false
                m.addOnCameraMoveStartedListener { reason ->
                    if (reason == MapLibreMap.OnCameraMoveStartedListener.REASON_API_GESTURE) movedByUser = true
                }
                m.addOnCameraIdleListener {
                    val bounds = m.projection.visibleRegion.latLngBounds
                    val target = m.cameraPosition.target ?: return@addOnCameraIdleListener
                    val camera = MapCamera(LatLon(target.latitude, target.longitude), m.cameraPosition.zoom)
                    idle?.invoke(BBox(bounds.longitudeWest, bounds.latitudeSouth, bounds.longitudeEast, bounds.latitudeNorth), camera)
                    if (movedByUser) userIdle?.invoke(camera)
                    movedByUser = false
                }
                m.addOnMapClickListener { point ->
                    val handler = click
                    if (handler != null) {
                        val screen: PointF = m.projection.toScreenLocation(point)
                        val id = m.queryRenderedFeatures(screen, LAYER_INCIDENTS).firstOrNull()?.getStringProperty("id")
                        val incident = currentOverlays.incidents.firstOrNull { it.id == id }
                        if (incident != null) {
                            handler(incident)
                            return@addOnMapClickListener true
                        }
                    }
                    val tap = mapClick ?: return@addOnMapClickListener false
                    tap(LatLon(point.latitude, point.longitude))
                    true
                }
                map = m
            }
        }
    }

    // Estilo claro u oscuro según el tema (S22); al cambiar de tema se recarga y se vuelven a agregar las capas.
    val oscuro = LocalAlertaColors.current.oscuro
    val themedStyle = MapDefaults.styleFor(styleUrl, oscuro)
    LaunchedEffect(map, themedStyle) {
        val m = map ?: return@LaunchedEffect
        if (!MapDefaults.isAllowedStyle(themedStyle)) {
            failed = true
            return@LaunchedEffect
        }
        style = null
        m.setStyle(Style.Builder().fromUri(themedStyle)) { loaded ->
            addOverlayLayers(loaded, oscuro)
            style = loaded
        }
    }

    LaunchedEffect(style, overlays) {
        val s = style ?: return@LaunchedEffect
        s.getSourceAs<GeoJsonSource>(SOURCE_INCIDENTS)?.setGeoJson(incidentsGeoJson(overlays.incidents))
        s.getSourceAs<GeoJsonSource>(SOURCE_ROUTE)?.setGeoJson(routeGeoJson(overlays.route))
        s.getLayerAs<CircleLayer>(LAYER_SELECTED)?.setFilter(Expression.eq(Expression.get("id"), overlays.selectedId ?: ""))
    }

    LaunchedEffect(map, focus?.id) {
        val m = map ?: return@LaunchedEffect
        when (val f = focus) {
            is MapFocus.Point -> m.animateCamera(CameraUpdateFactory.newLatLngZoom(LatLng(f.point.lat, f.point.lon), f.zoom))
            is MapFocus.Bounds -> when {
                f.points.size >= 2 -> {
                    val bounds = LatLngBounds.Builder().apply { f.points.forEach { include(LatLng(it.lat, it.lon)) } }.build()
                    m.animateCamera(CameraUpdateFactory.newLatLngBounds(bounds, 120))
                }
                f.points.size == 1 -> m.animateCamera(CameraUpdateFactory.newLatLngZoom(LatLng(f.points[0].lat, f.points[0].lon), 16.0))
            }
            null -> Unit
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

    val chips = LocalAlertaColors.current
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
                .background(chips.chipMapa, MaterialTheme.shapes.extraSmall)
                .padding(horizontal = 6.dp, vertical = 2.dp)
                .semantics { contentDescription = "Datos del mapa: OpenStreetMap contributors y OpenMapTiles" },
            style = MaterialTheme.typography.labelSmall,
            color = chips.onChipMapa,
        )
    }
}

/**
 * Capas propias sobre el estilo (S22): legibles en `bright.json` y en `dark.json`. Ruta con el acento del tema (azul
 * «Turno» con borde blanco en claro; menta «Radar» con halo en oscuro) y puntos con el color de su categoría
 * ([CategoriaColores]) y un borde que los separa del fondo.
 */
private fun addOverlayLayers(style: Style, oscuro: Boolean) {
    val acento = if (oscuro) Radar.Acc.toArgb() else Turno.Acc.toArgb()
    style.addSource(GeoJsonSource(SOURCE_ROUTE, routeGeoJson(emptyList())))
    style.addLayer(
        LineLayer(LAYER_ROUTE_CASING, SOURCE_ROUTE).withProperties(
            PropertyFactory.lineColor(if (oscuro) acento else AndroidColor.WHITE),
            PropertyFactory.lineOpacity(if (oscuro) 0.28f else 1f),
            PropertyFactory.lineWidth(if (oscuro) 13f else 9f),
            PropertyFactory.lineCap(Property.LINE_CAP_ROUND),
            PropertyFactory.lineJoin(Property.LINE_JOIN_ROUND),
        )
    )
    style.addLayer(
        LineLayer(LAYER_ROUTE, SOURCE_ROUTE).withProperties(
            PropertyFactory.lineColor(acento),
            PropertyFactory.lineWidth(5f),
            PropertyFactory.lineCap(Property.LINE_CAP_ROUND),
            PropertyFactory.lineJoin(Property.LINE_JOIN_ROUND),
        )
    )
    style.addSource(GeoJsonSource(SOURCE_INCIDENTS, incidentsGeoJson(emptyList())))
    style.addLayer(
        CircleLayer(LAYER_SELECTED, SOURCE_INCIDENTS).withProperties(
            PropertyFactory.circleRadius(15f),
            PropertyFactory.circleColor(acento),
            PropertyFactory.circleOpacity(0.35f),
            PropertyFactory.circleStrokeWidth(2f),
            PropertyFactory.circleStrokeColor(acento),
        ).withFilter(Expression.eq(Expression.get("id"), ""))
    )
    style.addLayer(
        CircleLayer(LAYER_INCIDENTS, SOURCE_INCIDENTS).withProperties(
            PropertyFactory.circleRadius(8f),
            PropertyFactory.circleStrokeWidth(2.5f),
            PropertyFactory.circleStrokeColor(CategoriaColores.borde(oscuro)),
            PropertyFactory.circleColor(
                Expression.match(
                    Expression.get("categoria"),
                    Expression.color(CategoriaColores.argb(null, oscuro)),
                    *CategoriaColores.CONOCIDAS.map { Expression.stop(it, Expression.color(CategoriaColores.argb(it, oscuro))) }.toTypedArray(),
                )
            ),
        )
    )
}

private fun incidentsGeoJson(incidents: List<PublicIncident>): FeatureCollection =
    FeatureCollection.fromFeatures(
        incidents.map { i ->
            Feature.fromGeometry(Point.fromLngLat(i.lon, i.lat)).apply {
                addStringProperty("id", i.id)
                addStringProperty("categoria", i.categoria ?: "")
            }
        }
    )

private fun routeGeoJson(route: List<LatLon>): FeatureCollection =
    if (route.size < 2) FeatureCollection.fromFeatures(emptyList())
    else FeatureCollection.fromFeatures(listOf(Feature.fromGeometry(LineString.fromLngLats(route.map { Point.fromLngLat(it.lon, it.lat) }))))
