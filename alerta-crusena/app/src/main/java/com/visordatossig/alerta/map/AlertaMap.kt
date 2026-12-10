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
import org.maplibre.android.style.layers.SymbolLayer
import org.maplibre.android.style.sources.GeoJsonSource
import org.maplibre.geojson.Feature
import org.maplibre.geojson.FeatureCollection
import org.maplibre.geojson.LineString
import org.maplibre.geojson.Point
import dagger.hilt.EntryPoint
import dagger.hilt.InstallIn
import dagger.hilt.android.EntryPointAccessors
import dagger.hilt.components.SingletonComponent

/** Acceso al estilo del mapa base desde el composable (que no tiene ViewModel propio). */
@EntryPoint
@InstallIn(SingletonComponent::class)
interface EstiloMapaEntryPoint {
    fun estiloMapa(): EstiloMapaRepository
}

/** Lo que se dibuja sobre el mapa base: incidentes validados (D24), la ruta segura y el incidente elegido. */
data class MapOverlays(
    val incidents: List<PublicIncident> = emptyList(),
    val route: List<LatLon> = emptyList(),
    /** Incidente elegido en el panel o en el mapa: se resalta con un anillo del color de acento. */
    val selectedId: String? = null,
    /** Lugares guardados (S26): ícono con estrella y etiqueta corta. */
    val favorites: List<FavoriteMarker> = emptyList(),
    /** Vehículo durante el viaje (S26). */
    val vehicle: VehicleMarker? = null,
)

/** Pedido de mover la cámara; [id] distinto = otro pedido aunque el destino sea el mismo. */
sealed interface MapFocus {
    val id: Long
    data class Point(val point: LatLon, val zoom: Double, override val id: Long = System.nanoTime()) : MapFocus
    data class Bounds(val points: List<LatLon>, override val id: Long = System.nanoTime()) : MapFocus
    /**
     * Cámara de navegación (S26): centro, rumbo, inclinación y zoom. [bottomPaddingPx] baja el vehículo hacia la parte
     * inferior (rumbo arriba); [animate] = false con «Reducir movimiento».
     */
    data class Follow(
        val center: LatLon,
        val bearing: Double,
        val tilt: Double,
        val zoom: Double,
        val animate: Boolean,
        val bottomPaddingPx: Double = 0.0,
        override val id: Long = System.nanoTime(),
    ) : MapFocus
}

data class MapCamera(val center: LatLon, val zoom: Double)

private const val SOURCE_INCIDENTS = "alerta-incidentes"
private const val LAYER_INCIDENTS = "alerta-incidentes-capa"
private const val LAYER_SELECTED = "alerta-incidente-elegido"
private const val SOURCE_ROUTE = "alerta-ruta"
private const val LAYER_ROUTE_CASING = "alerta-ruta-borde"
private const val LAYER_ROUTE = "alerta-ruta-capa"
private const val SOURCE_FAVORITES = "alerta-favoritos"
private const val LAYER_FAVORITES = "alerta-favoritos-capa"
private const val IMAGE_FAVORITE = "alerta-favorito"
private const val SOURCE_VEHICLE = "alerta-vehiculo"
private const val LAYER_VEHICLE = "alerta-vehiculo-capa"
private const val IMAGE_VEHICLE = "alerta-vehiculo"
/** La única fuente de letras que tienen los dos estilos de maps.devhooh.com (bright y dark). */
private const val LABEL_FONT = "Noto Sans Regular"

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
    /** Un lugar guardado tocado (S26). */
    onFavoriteClick: ((FavoriteMarker) -> Unit)? = null,
    /** La persona empezó a mover el mapa con el dedo (la navegación deja de seguir al vehículo). */
    onUserGesture: (() -> Unit)? = null,
) {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var failed by remember { mutableStateOf(false) }
    // S35: si MapLibre no pudo con el JSON ajustado, este mapa vuelve a la URL del servidor.
    var cargandoJson by remember { mutableStateOf(false) }
    var fallaJson by remember { mutableStateOf(false) }
    val estilos = remember(context) {
        runCatching { EntryPointAccessors.fromApplication(context.applicationContext, EstiloMapaEntryPoint::class.java).estiloMapa() }.getOrNull()
    }
    var map by remember { mutableStateOf<MapLibreMap?>(null) }
    var style by remember { mutableStateOf<Style?>(null) }
    val idle by rememberUpdatedState(onCameraIdle)
    val click by rememberUpdatedState(onIncidentClick)
    val userIdle by rememberUpdatedState(onUserCameraIdle)
    val mapClick by rememberUpdatedState(onMapClick)
    val favoriteClick by rememberUpdatedState(onFavoriteClick)
    val gesture by rememberUpdatedState(onUserGesture)
    val currentOverlays by rememberUpdatedState(overlays)
    val mapView = remember {
        MapView(context).apply {
            onCreate(Bundle())
            addOnDidFailLoadingMapListener { if (cargandoJson) fallaJson = true else failed = true }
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
                    if (reason == MapLibreMap.OnCameraMoveStartedListener.REASON_API_GESTURE) {
                        movedByUser = true
                        gesture?.invoke()
                    }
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
                    favoriteClick?.let { onFavorite ->
                        val screen: PointF = m.projection.toScreenLocation(point)
                        val id = m.queryRenderedFeatures(screen, LAYER_FAVORITES).firstOrNull()?.getStringProperty("id")
                        val favorite = currentOverlays.favorites.firstOrNull { it.id == id }
                        if (favorite != null) {
                            onFavorite(favorite)
                            return@addOnMapClickListener true
                        }
                    }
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
    // En oscuro, el dark.json del servidor con el ajuste de la Sala (S35); si no se puede, la URL del servidor.
    val oscuro = LocalAlertaColors.current.oscuro
    val themedStyle = MapDefaults.styleFor(styleUrl, oscuro)
    LaunchedEffect(map, themedStyle, fallaJson) {
        val m = map ?: return@LaunchedEffect
        if (!MapDefaults.isAllowedStyle(themedStyle)) {
            failed = true
            return@LaunchedEffect
        }
        val fuente = if (fallaJson) EstiloMapa.Url(themedStyle) else estilos?.estilo(themedStyle) ?: EstiloMapa.Url(themedStyle)
        style = null
        cargandoJson = fuente is EstiloMapa.Json
        val builder = when (fuente) {
            is EstiloMapa.Json -> Style.Builder().fromJson(fuente.json)
            is EstiloMapa.Url -> Style.Builder().fromUri(fuente.url)
        }
        m.setStyle(builder) { loaded ->
            addOverlayLayers(loaded, oscuro, context.resources.displayMetrics.density)
            style = loaded
        }
    }

    LaunchedEffect(style, overlays) {
        val s = style ?: return@LaunchedEffect
        s.getSourceAs<GeoJsonSource>(SOURCE_INCIDENTS)?.setGeoJson(incidentsGeoJson(overlays.incidents))
        s.getSourceAs<GeoJsonSource>(SOURCE_ROUTE)?.setGeoJson(routeGeoJson(overlays.route))
        s.getLayerAs<CircleLayer>(LAYER_SELECTED)?.setFilter(Expression.eq(Expression.get("id"), overlays.selectedId ?: ""))
        s.getSourceAs<GeoJsonSource>(SOURCE_FAVORITES)?.setGeoJson(favoritesGeoJson(overlays.favorites))
        s.getSourceAs<GeoJsonSource>(SOURCE_VEHICLE)?.setGeoJson(vehicleGeoJson(overlays.vehicle))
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
            is MapFocus.Follow -> {
                val position = CameraPosition.Builder()
                    .target(LatLng(f.center.lat, f.center.lon))
                    .bearing(f.bearing)
                    .tilt(f.tilt)
                    .zoom(f.zoom)
                    .padding(0.0, 0.0, 0.0, f.bottomPaddingPx)
                    .build()
                val update = CameraUpdateFactory.newCameraPosition(position)
                if (f.animate) m.easeCamera(update, FOLLOW_EASE_MS) else m.moveCamera(update)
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
private fun addOverlayLayers(style: Style, oscuro: Boolean, density: Float) {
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
    addDriverLayers(style, oscuro, density)
}

/** Lugares guardados y vehículo (S26), encima de la ruta y de los incidentes. */
private fun addDriverLayers(style: Style, oscuro: Boolean, density: Float) {
    val acento = if (oscuro) Radar.Acc.toArgb() else Turno.Acc.toArgb()
    val onAcento = if (oscuro) Radar.OnAcc.toArgb() else Turno.OnAcc.toArgb()
    val fondo = if (oscuro) Radar.Bg.toArgb() else Turno.Bg.toArgb()
    val texto = if (oscuro) Radar.Text.toArgb() else Turno.Tx.toArgb()
    style.addImage(IMAGE_FAVORITE, MapIcons.favorite(density, acento, onAcento, fondo))
    style.addImage(IMAGE_VEHICLE, MapIcons.vehicle(density, acento, fondo))
    style.addSource(GeoJsonSource(SOURCE_FAVORITES, favoritesGeoJson(emptyList())))
    style.addLayer(
        SymbolLayer(LAYER_FAVORITES, SOURCE_FAVORITES).withProperties(
            PropertyFactory.iconImage(IMAGE_FAVORITE),
            PropertyFactory.iconAllowOverlap(true),
            PropertyFactory.iconIgnorePlacement(true),
            PropertyFactory.textField(Expression.get("label")),
            PropertyFactory.textFont(arrayOf(LABEL_FONT)),
            PropertyFactory.textSize(13f),
            PropertyFactory.textAnchor(Property.TEXT_ANCHOR_TOP),
            PropertyFactory.textOffset(arrayOf(0f, 1.4f)),
            PropertyFactory.textOptional(true),
            PropertyFactory.textColor(texto),
            PropertyFactory.textHaloColor(fondo),
            PropertyFactory.textHaloWidth(1.6f),
        )
    )
    style.addSource(GeoJsonSource(SOURCE_VEHICLE, vehicleGeoJson(null)))
    style.addLayer(
        SymbolLayer(LAYER_VEHICLE, SOURCE_VEHICLE).withProperties(
            PropertyFactory.iconImage(IMAGE_VEHICLE),
            PropertyFactory.iconRotate(Expression.get("bearing")),
            PropertyFactory.iconRotationAlignment(Property.ICON_ROTATION_ALIGNMENT_MAP),
            PropertyFactory.iconPitchAlignment(Property.ICON_PITCH_ALIGNMENT_MAP),
            PropertyFactory.iconAllowOverlap(true),
            PropertyFactory.iconIgnorePlacement(true),
        )
    )
}

private const val FOLLOW_EASE_MS = 900

private fun favoritesGeoJson(favorites: List<FavoriteMarker>): FeatureCollection =
    FeatureCollection.fromFeatures(
        favorites.map { f ->
            Feature.fromGeometry(Point.fromLngLat(f.point.lon, f.point.lat)).apply {
                addStringProperty("id", f.id)
                addStringProperty("label", f.label)
            }
        }
    )

private fun vehicleGeoJson(vehicle: VehicleMarker?): FeatureCollection =
    if (vehicle == null) FeatureCollection.fromFeatures(emptyList())
    else FeatureCollection.fromFeatures(
        listOf(Feature.fromGeometry(Point.fromLngLat(vehicle.point.lon, vehicle.point.lat)).apply { addNumberProperty("bearing", vehicle.bearing) })
    )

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
