package com.visordatossig.alerta.ui.modes

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Place
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.map.MapOverlays
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.places.savedDestinations
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.components.AlertaTopBar
import com.visordatossig.alerta.ui.components.CategoriaBadge
import com.visordatossig.alerta.ui.components.GlassPanel
import com.visordatossig.alerta.ui.components.MonoStyle
import com.visordatossig.alerta.ui.places.PlacesScreen
import com.visordatossig.alerta.ui.report.MyReportsScreen
import com.visordatossig.alerta.ui.report.ReportScreen
import com.visordatossig.alerta.ui.nav.NavegacionScreen
import com.visordatossig.alerta.ui.theme.LocalAlertaColors

/**
 * Modo Ciudadano (D7) con el diseño 01 «Radar de calle» (S22): mapa a pantalla completa, marca y «Buscar calle o
 * destino» flotantes, panel deslizable con los incidentes validados de la vista, barra inferior «Radar» / «Ruta» /
 * «Reportar» / «Mis reportes» y el aviso de lluvia de la API. Sin datos de demostración: todo sale de la API y del
 * servidor de mapas.
 */
@Composable
fun CiudadanoScreen(mapStyleUrl: String, onOwnsTopBar: (Boolean) -> Unit = {}, viewModel: CiudadanoViewModel = hiltViewModel()) {
    var pane by rememberSaveable { mutableStateOf(CiudadanoPane.Map) }
    /** Reporte del aviso «Cambio de estado de tu reporte» que «Mis reportes» tiene que mostrar (T29). */
    var focusReport by rememberSaveable { mutableStateOf<String?>(null) }
    /** Tipo elegido en el selector de «Reportar» (mantener presionado); el reporte lo consume una vez. */
    var pickedTipo by rememberSaveable { mutableStateOf<Int?>(null) }
    val map by viewModel.map.collectAsStateWithLifecycle()
    val routeUi by viewModel.route.collectAsStateWithLifecycle()
    val searchOpen = routeUi.searchOpen
    // S26: viaje en auto a pantalla completa (sin la barra de la carcasa).
    val navigation: NavegacionViewModel = hiltViewModel()
    val trip by navigation.ui.collectAsStateWithLifecycle()
    var driving by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(driving, trip.active) { if (driving && !trip.active) driving = false }
    // L31: las pantallas completas (y la búsqueda de destino) traen su barra; la carcasa oculta la suya mientras se
    // muestran, así hay un solo botón de tema.
    val ownsTopBar by rememberUpdatedState(onOwnsTopBar)
    val hideShellBar = shellTopBarHidden(pane, searchOpen) || driving
    LaunchedEffect(hideShellBar) { ownsTopBar(hideShellBar) }
    DisposableEffect(Unit) { onDispose { ownsTopBar(false) } }
    // Un aviso tocado vuelve al mapa con su incidente.
    LaunchedEffect(map.focusOn, map.notice) { if (map.focusOn != null || map.notice != null) pane = CiudadanoPane.Map }
    // El cambio de estado de un reporte propio abre «Mis reportes» en ese reporte.
    LaunchedEffect(map.openReport) {
        map.openReport?.let { id ->
            focusReport = id
            pane = CiudadanoPane.MyReports
            viewModel.reportOpened()
        }
    }
    if (driving && trip.active) {
        NavegacionScreen(
            mapStyleUrl = mapStyleUrl,
            favorites = remember(routeUi.saved) { Favoritos.markers(routeUi.saved) },
            viewModel = navigation,
            onFinish = {
                navigation.stop()
                driving = false
            },
        )
        return
    }
    when (pane) {
        CiudadanoPane.Report -> {
            BackHandler { pane = CiudadanoPane.Map }
            ReportScreen(
                mapStyleUrl,
                onClose = { pane = CiudadanoPane.Map },
                onOpenMyReports = { pane = CiudadanoPane.MyReports },
                preselectTipo = pickedTipo,
                onPreselectHandled = { pickedTipo = null },
            )
        }
        CiudadanoPane.MyReports -> MyReportsScreen(
            onBack = { pane = CiudadanoPane.Map },
            focusId = focusReport,
            onFocusHandled = { focusReport = null },
        )
        CiudadanoPane.Places -> PlacesScreen(mapStyleUrl, onBack = { pane = CiudadanoPane.Map })
        CiudadanoPane.Map -> CiudadanoMap(
            mapStyleUrl = mapStyleUrl,
            viewModel = viewModel,
            onReport = { pane = CiudadanoPane.Report },
            onReportTipo = { id ->
                pickedTipo = id
                pane = CiudadanoPane.Report
            },
            onMyReports = { pane = CiudadanoPane.MyReports },
            onPlaces = { pane = CiudadanoPane.Places },
            onStartTrip = { place, found ->
                navigation.start(place, found)
                driving = true
            },
        )
    }
}

@Composable
private fun CiudadanoMap(
    mapStyleUrl: String,
    viewModel: CiudadanoViewModel,
    onReport: () -> Unit,
    onReportTipo: (Int) -> Unit,
    onMyReports: () -> Unit,
    onPlaces: () -> Unit,
    onStartTrip: (Place, RouteOutcome.Found) -> Unit,
) {
    val map by viewModel.map.collectAsStateWithLifecycle()
    val route by viewModel.route.collectAsStateWithLifecycle()
    val rain by viewModel.rain.collectAsStateWithLifecycle()
    val picker by viewModel.picker.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var pendingPlace by remember { mutableStateOf<Place?>(null) }
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        pendingPlace?.let(viewModel::chooseDestination)
        pendingPlace = null
    }
    val choose: (Place) -> Unit = { place ->
        if (context.hasLocationPermission()) viewModel.chooseDestination(place)
        else {
            pendingPlace = place
            locationPermission.launch(LOCATION_PERMISSIONS)
        }
    }
    var tab by rememberSaveable { mutableStateOf(RadarTab.Radar) }
    var sheet by rememberSaveable { mutableStateOf(SheetSize.Half) }
    var rainOpen by rememberSaveable { mutableStateOf(false) }
    var focus by remember { mutableStateOf<MapFocus?>(null) }
    val found = route.outcome as? RouteOutcome.Found
    LaunchedEffect(Unit) {
        viewModel.loadRain()
        // S26: los lugares guardados se dibujan en el mapa.
        viewModel.loadSaved()
    }
    val favorites = remember(route.saved) { Favoritos.markers(route.saved) }
    LaunchedEffect(found) { if (found != null) focus = MapFocus.Bounds(found.geometry) }
    // Elegir un destino lleva a la pestaña «Ruta».
    LaunchedEffect(route.computing, route.outcome) { if (route.computing || route.outcome != null) tab = RadarTab.Ruta }
    LaunchedEffect(map.focusOn) {
        map.focusOn?.let { point ->
            focus = MapFocus.Point(point, 16.0)
            viewModel.focusHandled()
        }
    }
    val items = remember(map.incidents, map.center) { RadarModel.items(map.incidents, map.center) }
    val selectIncident: (PublicIncident) -> Unit = { incident ->
        viewModel.select(incident)
        focus = MapFocus.Point(LatLon(incident.lat, incident.lon), 16.0)
        sheet = SheetSize.Peek
        tab = RadarTab.Radar
    }

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val fullDp = (maxHeight.value * 0.62f).coerceAtLeast(SheetSize.HALF_DP)
        val sheetDp = if (tab == RadarTab.Radar) sheet.heightDp(fullDp) else 0f
        AlertaMap(
            styleUrl = mapStyleUrl,
            modifier = Modifier.fillMaxSize(),
            attributionPadding = Modifier.padding(bottom = (RADAR_BAR_DP + sheetDp + if (tab == RadarTab.Ruta) ROUTE_SHEET_RESERVE else 0f).dp),
            initialCamera = viewModel.camera,
            overlays = MapOverlays(incidents = map.incidents, route = found?.geometry.orEmpty(), selectedId = map.selected?.id, favorites = favorites),
            focus = focus,
            onCameraIdle = viewModel::onCameraIdle,
            onIncidentClick = selectIncident,
            onFavoriteClick = { marker ->
                if (context.hasLocationPermission()) viewModel.chooseFavorite(marker) else choose(Favoritos.place(marker))
            },
        )

        RadarTop(
            destination = route.destination?.label,
            onSearch = viewModel::openSearch,
            onPlaces = onPlaces,
            map = map,
            onDismissNotice = viewModel::dismissNotice,
            onRetry = viewModel::refreshIncidents,
            rain = rain,
            rainOpen = rainOpen,
            onToggleRain = { rainOpen = !rainOpen },
            modifier = Modifier.align(Alignment.TopCenter),
        )

        Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth()) {
            Column(Modifier.fillMaxWidth().padding(bottom = RADAR_BAR_DP.dp)) {
                map.selected?.let { incident ->
                    IncidentCard(
                        incident = incident,
                        distancia = items.firstOrNull { it.incident.id == incident.id }?.distancia,
                        onClose = { viewModel.select(null) },
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                    )
                }
                when (tab) {
                    RadarTab.Radar -> IncidentSheet(
                        size = sheet,
                        fullDp = fullDp,
                        onSize = { sheet = it },
                        items = items,
                        loading = !map.incidentsLoaded,
                        selectedId = map.selected?.id,
                        onSelect = { selectIncident(it.incident) },
                    )
                    RadarTab.Ruta -> RouteSheet(
                        route = route,
                        onSearch = viewModel::openSearch,
                        onRetry = viewModel::computeRoute,
                        onClose = viewModel::clearRoute,
                        onStartTrip = found?.takeIf { it.geometry.size >= 2 }?.let { trip ->
                            route.destination?.let { place -> { onStartTrip(place, trip) } }
                        },
                    )
                }
            }
            RadarBottomBar(
                tab = tab,
                onTab = { tab = it },
                onReportTap = onReport,
                onReportHold = viewModel::openPicker,
                onMyReports = onMyReports,
                modifier = Modifier.align(Alignment.BottomCenter),
            )
        }

        if (picker.open) {
            TypePicker(
                ui = picker,
                onPick = { tipo ->
                    viewModel.closePicker()
                    onReportTipo(tipo.idTipo)
                },
                onRetry = viewModel::openPicker,
                onClose = viewModel::closePicker,
            )
        }

        if (route.searchOpen) {
            BackHandler(onBack = viewModel::closeSearch)
            DestinationSearch(route, onQuery = viewModel::onQueryChange, onChoose = choose, onClose = viewModel::closeSearch)
        }
    }
}

/** Pestañas de la barra inferior del radar. */
enum class RadarTab { Radar, Ruta }

private const val ROUTE_SHEET_RESERVE = 200f

/** Marca y búsqueda flotantes (`.top` del 01). */
@Composable
private fun RadarTop(
    destination: String?,
    onSearch: () -> Unit,
    onPlaces: () -> Unit,
    map: MapUi,
    onDismissNotice: () -> Unit,
    onRetry: () -> Unit,
    rain: com.visordatossig.alerta.clima.RainBanner?,
    rainOpen: Boolean,
    onToggleRain: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    Column(modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            GlassPanel {
                Row(Modifier.heightIn(min = 48.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Box(
                        Modifier.size(18.dp).clip(CircleShape).background(scheme.primary.copy(alpha = 0.22f)),
                        contentAlignment = Alignment.Center,
                    ) { Box(Modifier.size(10.dp).clip(CircleShape).background(scheme.primary)) }
                    Spacer(Modifier.width(8.dp))
                    Text("Alerta Cruceña", fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleSmall)
                }
            }
            GlassPanel(Modifier.weight(1f).clickable(role = Role.Button, onClickLabel = "Buscar un destino", onClick = onSearch)) {
                Row(Modifier.heightIn(min = 48.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Search, contentDescription = null, tint = scheme.onSurfaceVariant, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(8.dp))
                    Text(
                        destination ?: "Buscar calle o destino",
                        color = if (destination == null) scheme.onSurfaceVariant else scheme.onSurface,
                        style = MaterialTheme.typography.bodyMedium,
                        maxLines = 1,
                    )
                }
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            GlassPanel(Modifier.clickable(role = Role.Button, onClick = onPlaces)) {
                Row(Modifier.heightIn(min = 40.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Place, contentDescription = null, tint = scheme.primary, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text("Mis lugares", fontWeight = FontWeight.SemiBold, style = MaterialTheme.typography.labelLarge)
                }
            }
        }
        RadarBanners(map, onDismissNotice, onRetry)
        rain?.let { RainBannerView(it, open = rainOpen, onToggle = onToggleRain) }
    }
}

/** Incidente elegido en el mapa o en el panel. */
@Composable
private fun IncidentCard(incident: PublicIncident, distancia: String?, onClose: () -> Unit, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    GlassPanel(modifier.fillMaxWidth(), shape = com.visordatossig.alerta.ui.components.AlertaShapes.Panel) {
        Row(Modifier.padding(start = 12.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            CategoriaBadge(incident.categoria)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(incident.tipo ?: RadarModel.SIN_TIPO, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                RadarModel.detalle(incident).takeIf { it.isNotBlank() }?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant) }
                distancia?.let { Text("$it del centro del mapa", style = MonoStyle.merge(MaterialTheme.typography.labelSmall), color = scheme.primary) }
            }
            IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Cerrar el incidente") }
        }
    }
}

/** Búsqueda de destino (Photon y lugares guardados) a pantalla completa, con su propia barra y el botón de tema. */
@Composable
private fun DestinationSearch(route: RouteUi, onQuery: (String) -> Unit, onChoose: (Place) -> Unit, onClose: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val colors = LocalAlertaColors.current
    Surface(Modifier.fillMaxSize(), color = scheme.background) {
        Column(Modifier.fillMaxSize()) {
            AlertaTopBar("Buscar calle o destino", onBack = onClose, backLabel = "Volver al mapa")
            // De borde a borde el teclado no achica la ventana: los resultados quedan por encima de él.
            Column(Modifier.fillMaxSize().imePadding().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                val typed = route.query.trim().length
                OutlinedTextField(
                    value = route.query,
                    onValueChange = onQuery,
                    label = { Text("Dirección o lugar") },
                    placeholder = { Text("Por ejemplo: Hospital Japonés") },
                    leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                    trailingIcon = {
                        if (route.query.isNotEmpty()) IconButton(onClick = { onQuery("") }) { Icon(Icons.Filled.Close, contentDescription = "Borrar la búsqueda") }
                    },
                    supportingText = {
                        if (typed in 1 until CiudadanoCopy.SEARCH_MIN) Text("Escribí al menos ${CiudadanoCopy.SEARCH_MIN} letras.")
                    },
                    isError = route.searchError != null,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                    shape = com.visordatossig.alerta.ui.components.AlertaShapes.Control,
                    modifier = Modifier.fillMaxWidth(),
                )
                val saved = savedDestinations(route.saved, route.query)
                when (val hint = searchHint(route, saved.size)) {
                    SearchHint.Searching -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
                        Text("Buscando…", color = scheme.onSurfaceVariant)
                    }
                    is SearchHint.Error -> com.visordatossig.alerta.ui.components.AlertaBanner(
                        com.visordatossig.alerta.ui.components.BannerKind.Error,
                        body = hint.message,
                    )
                    SearchHint.NotFound -> Text("No encontramos ese lugar. Probá con otra dirección.", color = scheme.onSurfaceVariant)
                    SearchHint.Prompt -> Text("Escribí una calle, un barrio o un lugar conocido.", color = scheme.onSurfaceVariant)
                    SearchHint.None -> Unit
                }
                LazyColumn(Modifier.weight(1f)) {
                    if (saved.isNotEmpty()) {
                        item { com.visordatossig.alerta.ui.components.SectionLabel("Tus lugares", Modifier.padding(vertical = 6.dp), color = scheme.primary) }
                        items(saved, key = { "lugar-" + it.id }) { place -> PlaceRow(place.label, saved = true) { onChoose(place) } }
                    }
                    route.savedError?.let { message ->
                        item { Text("No se pudieron cargar tus lugares. $message", color = scheme.onSurfaceVariant, style = MaterialTheme.typography.bodySmall) }
                    }
                    if (route.results.isNotEmpty()) {
                        item { com.visordatossig.alerta.ui.components.SectionLabel("Resultados", Modifier.padding(vertical = 6.dp)) }
                    }
                    items(route.results, key = { it.id }) { place -> PlaceRow(place.label, saved = false) { onChoose(place) } }
                }
                Text(
                    "Búsqueda: Photon sobre datos de © OpenStreetMap contributors",
                    style = MaterialTheme.typography.labelSmall,
                    color = colors.onChipMapa,
                    modifier = Modifier.padding(bottom = 12.dp),
                )
            }
        }
    }
}

@Composable
private fun PlaceRow(label: String, saved: Boolean, onClick: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    Row(
        Modifier.fillMaxWidth().heightIn(min = 52.dp).clickable(role = Role.Button, onClick = onClick).padding(vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(if (saved) Icons.Filled.Place else Icons.Filled.Search, contentDescription = null, tint = if (saved) scheme.primary else scheme.onSurfaceVariant)
        Spacer(Modifier.width(10.dp))
        Text(label, style = MaterialTheme.typography.bodyLarge)
    }
    HorizontalDivider(color = scheme.outlineVariant)
}

/** Para que el texto del botón «Entendido» del aviso de un solo uso no se repita en cada banner. */
@Composable
internal fun BannerAction(text: String, onClick: () -> Unit) {
    TextButton(onClick = onClick, modifier = Modifier.heightIn(min = 48.dp)) { Text(text, fontWeight = FontWeight.Bold) }
}
