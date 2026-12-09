package com.visordatossig.alerta.ui.modes

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ListAlt
import androidx.compose.material.icons.filled.Campaign
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Place
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExtendedFloatingActionButton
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
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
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
import com.visordatossig.alerta.report.estadoCiudadano
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.RoadSign
import com.visordatossig.alerta.ui.places.PlacesScreen
import com.visordatossig.alerta.ui.report.MyReportsScreen
import com.visordatossig.alerta.ui.report.ReportScreen
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * Modo Ciudadano (D7): base 03 Ruta segura —la pantalla empieza con «¿A dónde vas?» sobre el mapa— y el botón de
 * reporte rápido siempre visible de 01 Radar de calle. El mapa muestra solo incidentes validados (D24). Sin datos de
 * demostración: todo sale de la API y del servidor de mapas.
 */
@Composable
fun CiudadanoScreen(mapStyleUrl: String, onOwnsTopBar: (Boolean) -> Unit = {}, viewModel: CiudadanoViewModel = hiltViewModel()) {
    var pane by rememberSaveable { mutableStateOf(CiudadanoPane.Map) }
    /** Reporte del aviso «Cambio de estado de tu reporte» que «Mis reportes» tiene que mostrar (T29). */
    var focusReport by rememberSaveable { mutableStateOf<String?>(null) }
    val map by viewModel.map.collectAsStateWithLifecycle()
    // L31: las pantallas completas traen su barra; la carcasa oculta la suya mientras se muestran.
    val ownsTopBar by rememberUpdatedState(onOwnsTopBar)
    LaunchedEffect(pane) { ownsTopBar(pane.ownsTopBar) }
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
    when (pane) {
        CiudadanoPane.Report -> {
            BackHandler { pane = CiudadanoPane.Map }
            ReportScreen(mapStyleUrl, onClose = { pane = CiudadanoPane.Map }, onOpenMyReports = { pane = CiudadanoPane.MyReports })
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
            onMyReports = { pane = CiudadanoPane.MyReports },
            onPlaces = { pane = CiudadanoPane.Places },
        )
    }
}

@Composable
private fun CiudadanoMap(mapStyleUrl: String, viewModel: CiudadanoViewModel, onReport: () -> Unit, onMyReports: () -> Unit, onPlaces: () -> Unit) {
    val map by viewModel.map.collectAsStateWithLifecycle()
    val route by viewModel.route.collectAsStateWithLifecycle()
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
    var focus by remember { mutableStateOf<MapFocus?>(null) }
    val found = route.outcome as? RouteOutcome.Found
    LaunchedEffect(found) { if (found != null) focus = MapFocus.Bounds(found.geometry) }
    LaunchedEffect(map.focusOn) {
        map.focusOn?.let { point ->
            focus = MapFocus.Point(point, 16.0)
            viewModel.focusHandled()
        }
    }

    Box(Modifier.fillMaxSize()) {
        AlertaMap(
            styleUrl = mapStyleUrl,
            modifier = Modifier.fillMaxSize(),
            initialCamera = viewModel.camera,
            overlays = MapOverlays(incidents = map.incidents, route = found?.geometry.orEmpty()),
            focus = focus,
            onCameraIdle = viewModel::onCameraIdle,
            onIncidentClick = viewModel::select,
        )
        Column(Modifier.align(Alignment.TopCenter).padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            RoadSign {
                Text("¿A dónde vas?", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold, color = RutaSegura.OnSign)
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = RutaSegura.Card,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .clickable(role = Role.Button, onClickLabel = "Elegir destino", onClick = viewModel::openSearch),
                ) {
                    Row(Modifier.padding(horizontal = 12.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                        Icon(Icons.Filled.Search, contentDescription = null, tint = RutaSegura.Muted)
                        Spacer(Modifier.width(8.dp))
                        Text(
                            route.destination?.label ?: "Elegí tu destino",
                            color = if (route.destination == null) RutaSegura.Muted else RutaSegura.Ink,
                            style = MaterialTheme.typography.bodyLarge,
                            maxLines = 1,
                        )
                    }
                }
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                MapChip("Mis lugares", Icons.Filled.Place, onPlaces)
                MapChip("Mis reportes", Icons.AutoMirrored.Filled.ListAlt, onMyReports)
            }
            map.notice?.let { message ->
                Surface(shape = RoundedCornerShape(10.dp), color = RutaSegura.Warn) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(message, color = RutaSegura.OnWarn, modifier = Modifier.weight(1f).padding(10.dp))
                        TextButton(onClick = viewModel::dismissNotice) { Text("Entendido") }
                    }
                }
            }
            map.incidentsError?.let { message ->
                Surface(shape = RoundedCornerShape(10.dp), color = RutaSegura.Warn) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text("No se pudieron actualizar los incidentes. $message", color = RutaSegura.OnWarn, modifier = Modifier.weight(1f).padding(10.dp))
                        TextButton(onClick = viewModel::refreshIncidents) { Text("Reintentar") }
                    }
                }
            }
        }

        Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(start = 12.dp, end = 12.dp, bottom = 28.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            map.selected?.let { IncidentCard(it, onClose = { viewModel.select(null) }) }
            if (route.computing || route.outcome != null) {
                RouteCard(route.computing, route.outcome, route.destination, onRetry = viewModel::computeRoute, onClose = viewModel::clearRoute)
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                ExtendedFloatingActionButton(
                    onClick = onReport,
                    modifier = Modifier.heightIn(min = 56.dp),
                    containerColor = RutaSegura.Haz,
                    contentColor = RutaSegura.OnSign,
                    icon = { Icon(Icons.Filled.Campaign, contentDescription = null) },
                    text = { Text("Reportar", style = MaterialTheme.typography.titleMedium) },
                )
            }
        }

        if (route.searchOpen) {
            BackHandler(onBack = viewModel::closeSearch)
            DestinationSearch(route, onQuery = viewModel::onQueryChange, onChoose = choose, onClose = viewModel::closeSearch)
        }
    }
}

@Composable
private fun MapChip(label: String, icon: androidx.compose.ui.graphics.vector.ImageVector, onClick: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(20.dp),
        color = RutaSegura.Card,
        border = BorderStroke(1.dp, RutaSegura.Line),
        modifier = Modifier.heightIn(min = 40.dp).clickable(role = Role.Button, onClick = onClick),
    ) {
        Row(Modifier.padding(horizontal = 12.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, contentDescription = null, tint = RutaSegura.Sign)
            Spacer(Modifier.width(6.dp))
            Text(label, color = RutaSegura.Sign, fontWeight = FontWeight.SemiBold)
        }
    }
}

@Composable
private fun DestinationSearch(route: RouteUi, onQuery: (String) -> Unit, onChoose: (Place) -> Unit, onClose: () -> Unit) {
    Surface(Modifier.fillMaxSize(), color = RutaSegura.Paper) {
        Column(Modifier.fillMaxSize().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = onClose) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver al mapa") }
                Text("Elegí tu destino", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            }
            OutlinedTextField(
                value = route.query,
                onValueChange = onQuery,
                label = { Text("Dirección o lugar") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )
            val saved = savedDestinations(route.saved, route.query)
            when {
                route.searching -> CircularProgressIndicator(Modifier.size(24.dp))
                route.searchError != null -> Text(route.searchError, color = MaterialTheme.colorScheme.error)
                route.query.trim().length >= CiudadanoCopy.SEARCH_MIN && route.results.isEmpty() && saved.isEmpty() ->
                    Text("No encontramos ese lugar. Probá con otra dirección.", color = RutaSegura.Muted)
                route.query.trim().length < CiudadanoCopy.SEARCH_MIN -> Text("Escribí al menos 3 letras.", color = RutaSegura.Muted)
            }
            LazyColumn {
                if (saved.isNotEmpty()) {
                    item { Text("Tus lugares", style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold, color = RutaSegura.Sign) }
                    items(saved, key = { it.id }) { place ->
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(role = Role.Button) { onChoose(place) }.padding(vertical = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(Icons.Filled.Place, contentDescription = null, tint = RutaSegura.Sign)
                            Spacer(Modifier.width(8.dp))
                            Text(place.label, style = MaterialTheme.typography.bodyLarge)
                        }
                        HorizontalDivider()
                    }
                }
                route.savedError?.let { message ->
                    item { Text("No se pudieron cargar tus lugares. $message", color = RutaSegura.Muted, style = MaterialTheme.typography.bodySmall) }
                }
                items(route.results, key = { it.id }) { place ->
                    Text(
                        place.label,
                        style = MaterialTheme.typography.bodyLarge,
                        modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(role = Role.Button) { onChoose(place) }.padding(vertical = 12.dp),
                    )
                    HorizontalDivider()
                }
            }
            Text("Búsqueda: Photon sobre datos de © OpenStreetMap contributors", style = MaterialTheme.typography.labelSmall, color = RutaSegura.Muted)
        }
    }
}

@Composable
private fun RouteCard(computing: Boolean, outcome: RouteOutcome?, destination: Place?, onRetry: () -> Unit, onClose: () -> Unit) {
    val bad = outcome is RouteOutcome.NoRoute || outcome is RouteOutcome.OutsideNetwork || outcome is RouteOutcome.Error
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = if (bad) RutaSegura.BadSoft else RutaSegura.Card,
        border = BorderStroke(1.dp, RutaSegura.Line),
        shadowElevation = 4.dp,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    destination?.let { "Ruta segura a ${it.label}" } ?: "Ruta segura",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                    maxLines = 2,
                )
                IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Quitar la ruta") }
            }
            when (outcome) {
                null -> if (computing) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    CircularProgressIndicator(Modifier.size(20.dp))
                    Text("Calculando una ruta que evite los tramos afectados…")
                }
                is RouteOutcome.Found -> {
                    RouteFormat.summary(outcome.distanceM, outcome.durationS)?.let { Text(it, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold) }
                    Text(RouteFormat.motor(outcome.motor))
                }
                is RouteOutcome.NoRoute -> {
                    Text(RouteMessages.NO_ROUTE, fontWeight = FontWeight.Bold, color = RutaSegura.Bad)
                    Text("Todos los caminos al destino pasan por un tramo cortado.")
                }
                is RouteOutcome.OutsideNetwork -> Text(RouteMessages.outsideNetwork(outcome.point), color = RutaSegura.Bad)
                is RouteOutcome.Error -> {
                    Text("No se pudo calcular la ruta.", fontWeight = FontWeight.Bold, color = RutaSegura.Bad)
                    Text(outcome.message)
                    Button(onClick = onRetry) { Text("Reintentar") }
                }
            }
            outcome?.offline?.let { offline ->
                Text(RouteMessages.OFFLINE, fontWeight = FontWeight.SemiBold)
                RouteFormat.restrictionsAt(offline.restrictionsAt)?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                Text(RouteMessages.OFFLINE_DETAIL, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
            }
            if (outcome?.osrmUnavailable == true && outcome !is RouteOutcome.Error) Text(RouteMessages.OSRM_DOWN, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
            RouteFormat.snapshot(outcome?.osmSnapshot)?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted) }
        }
    }
}

@Composable
private fun IncidentCard(incident: PublicIncident, onClose: () -> Unit) {
    val estado = estadoCiudadano(incident.estado ?: "", null)
    Surface(shape = RoundedCornerShape(12.dp), color = RutaSegura.Card, border = BorderStroke(1.dp, RutaSegura.Line), shadowElevation = 4.dp, modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.padding(14.dp), verticalAlignment = Alignment.Top) {
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(incident.tipo ?: "Incidente", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                Text(incident.derivadoA ?: estado.titulo, color = RutaSegura.Sign, fontWeight = FontWeight.SemiBold)
                RouteFormat.dateTime(incident.vigenteHasta)?.let { Text("Vigente hasta $it", style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted) }
            }
            IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Cerrar") }
        }
    }
}
