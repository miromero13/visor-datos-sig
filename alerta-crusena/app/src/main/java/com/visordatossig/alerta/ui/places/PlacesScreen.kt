package com.visordatossig.alerta.ui.places

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.LocationOn
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapDefaults
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.places.PlacesMessages
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * «Mis lugares» (PT-24), pantalla completa con su propia barra. Lista con «Recibir avisos» y borrar; alta con nombre,
 * desde el mapa o desde la ubicación actual. El máximo por cuenta y sus mensajes vienen del servidor.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PlacesScreen(mapStyleUrl: String, onBack: () -> Unit, viewModel: PlacesViewModel = hiltViewModel()) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val draft = ui.draft
    val back: () -> Unit = { if (draft != null) viewModel.cancelAdd() else onBack() }
    BackHandler(onBack = back)
    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text(if (draft == null) "Mis lugares" else "Guardar un lugar") },
            navigationIcon = {
                IconButton(onClick = back) {
                    Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = if (draft == null) "Volver al mapa" else "Volver a mis lugares")
                }
            },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = RutaSegura.Sign,
                titleContentColor = RutaSegura.OnSign,
                navigationIconContentColor = RutaSegura.OnSign,
            ),
        )
        if (draft == null) PlacesList(ui, viewModel) else AddPlaceForm(mapStyleUrl, draft, viewModel)
    }
}

@Composable
private fun PlacesList(ui: PlacesUi, viewModel: PlacesViewModel) {
    var confirmDelete by remember { mutableStateOf<LugarGuardado?>(null) }
    var editing by remember { mutableStateOf<LugarGuardado?>(null) }
    var editName by remember { mutableStateOf("") }
    LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        item {
            Spacer(Modifier.height(8.dp))
            Text(
                "Guardá los lugares que te importan. Cuando se confirme un incidente cerca de uno con «Recibir avisos», te avisamos. " +
                    "También aparecen como destinos rápidos en «¿A dónde vas?».",
                color = RutaSegura.Muted,
            )
        }
        ui.summary?.let { item { Text(it, fontWeight = FontWeight.SemiBold) } }
        ui.message?.let { message ->
            item {
                Surface(shape = RoundedCornerShape(10.dp), color = RutaSegura.Card, border = BorderStroke(1.dp, RutaSegura.Line)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(message, modifier = Modifier.weight(1f).padding(10.dp))
                        TextButton(onClick = viewModel::dismissMessage) { Text("Entendido") }
                    }
                }
            }
        }
        when {
            ui.loading -> item {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    CircularProgressIndicator(Modifier.size(24.dp))
                    Text("Cargando tus lugares…")
                }
            }
            ui.error != null -> item {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(ui.error, color = MaterialTheme.colorScheme.error)
                    Button(onClick = viewModel::refresh) { Text("Volver a intentar") }
                }
            }
            ui.items.isEmpty() -> item { Text("Todavía no guardaste lugares.", color = RutaSegura.Muted) }
        }
        items(ui.items, key = { it.id }) { lugar ->
            PlaceCard(
                lugar = lugar,
                busy = lugar.id in ui.busy,
                onNotices = { viewModel.setNotices(lugar, it) },
                onRename = { editing = lugar; editName = lugar.nombre },
                onDelete = { confirmDelete = lugar },
            )
        }
        if (!ui.loading && ui.error == null) {
            item {
                Button(
                    onClick = viewModel::startAdd,
                    modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = RutaSegura.Sign, contentColor = RutaSegura.OnSign),
                ) {
                    Icon(Icons.Filled.Add, contentDescription = null)
                    Text(" Guardar un lugar")
                }
                Spacer(Modifier.height(16.dp))
            }
        }
    }
    confirmDelete?.let { lugar ->
        AlertDialog(
            onDismissRequest = { confirmDelete = null },
            title = { Text("¿Borrar «${lugar.nombre}»?") },
            text = { Text("Dejás de recibir avisos de ese lugar.") },
            confirmButton = { TextButton(onClick = { confirmDelete = null; viewModel.delete(lugar) }) { Text("Borrar") } },
            dismissButton = { TextButton(onClick = { confirmDelete = null }) { Text("Cancelar") } },
        )
    }
    editing?.let { lugar ->
        val trimmed = editName.trim()
        AlertDialog(
            onDismissRequest = { editing = null },
            title = { Text("Cambiar nombre") },
            text = {
                OutlinedTextField(
                    value = editName,
                    onValueChange = { editName = it.take(PlacesMessages.MAX_NOMBRE) },
                    label = { Text("Nombre del lugar") },
                    supportingText = { Text("${editName.length}/${PlacesMessages.MAX_NOMBRE}") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            },
            confirmButton = {
                TextButton(
                    onClick = { editing = null; viewModel.rename(lugar, editName) },
                    enabled = trimmed.isNotEmpty(),
                ) { Text("Guardar") }
            },
            dismissButton = { TextButton(onClick = { editing = null }) { Text("Cancelar") } },
        )
    }
}

@Composable
private fun PlaceCard(lugar: LugarGuardado, busy: Boolean, onNotices: (Boolean) -> Unit, onRename: () -> Unit, onDelete: () -> Unit) {
    Surface(shape = RoundedCornerShape(12.dp), color = RutaSegura.Card, border = BorderStroke(1.dp, RutaSegura.Line), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(start = 14.dp, top = 6.dp, bottom = 6.dp, end = 4.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Filled.LocationOn, contentDescription = null, tint = RutaSegura.Sign)
                Text(lugar.nombre, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f).padding(start = 8.dp))
                if (busy) CircularProgressIndicator(Modifier.size(20.dp).padding(end = 8.dp))
                IconButton(onClick = onRename, enabled = !busy) { Icon(Icons.Filled.Edit, contentDescription = "Cambiar nombre de ${lugar.nombre}") }
                IconButton(onClick = onDelete, enabled = !busy) { Icon(Icons.Filled.Delete, contentDescription = "Borrar ${lugar.nombre}") }
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Recibir avisos", modifier = Modifier.weight(1f))
                Switch(checked = lugar.recibirAvisos, onCheckedChange = onNotices, enabled = !busy, modifier = Modifier.padding(end = 10.dp))
            }
        }
    }
}

@Composable
private fun AddPlaceForm(mapStyleUrl: String, draft: PlaceDraft, viewModel: PlacesViewModel) {
    val context = LocalContext.current
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.useCurrentLocation() else viewModel.locationPermissionDenied()
    }
    var focus by remember { mutableStateOf<MapFocus?>(null) }
    var gpsRequested by remember { mutableStateOf(false) }
    // Cuando llega el GPS, el mapa se centra ahí; después la persona puede ajustarlo moviendo el mapa.
    LaunchedEffect(draft.locating, draft.point) {
        val point = draft.point
        if (gpsRequested && !draft.locating && point != null) {
            gpsRequested = false
            focus = MapFocus.Point(point, 17.0)
        }
    }
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        OutlinedTextField(
            value = draft.nombre,
            onValueChange = viewModel::setName,
            label = { Text("Nombre del lugar") },
            placeholder = { Text("Por ejemplo: «Casa» o «Colegio de los chicos»") },
            supportingText = { Text("${draft.nombre.length}/${PlacesMessages.MAX_NOMBRE}") },
            singleLine = true,
            modifier = Modifier.fillMaxWidth(),
        )
        Box(Modifier.fillMaxWidth().height(260.dp)) {
            AlertaMap(
                styleUrl = mapStyleUrl,
                modifier = Modifier.fillMaxSize(),
                initialCamera = MapCamera(draft.point ?: LatLon(MapDefaults.START_LATITUDE, MapDefaults.START_LONGITUDE), if (draft.point != null) 17.0 else 14.0),
                focus = focus,
                onUserCameraIdle = { viewModel.setPointFromMap(it.center) },
            )
            Icon(
                Icons.Filled.LocationOn,
                contentDescription = "Punto del lugar",
                tint = RutaSegura.Haz,
                modifier = Modifier.align(Alignment.Center).size(40.dp).padding(bottom = 20.dp),
            )
        }
        Text(
            if (draft.point == null) "Mové el mapa hasta el lugar o usá tu ubicación." else "Mové el mapa para ajustar el punto.",
            style = MaterialTheme.typography.bodyMedium,
            color = RutaSegura.Muted,
        )
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            OutlinedButton(
                onClick = {
                    gpsRequested = true
                    if (context.hasLocationPermission()) viewModel.useCurrentLocation() else locationPermission.launch(LOCATION_PERMISSIONS)
                },
                enabled = !draft.locating,
            ) {
                Icon(Icons.Filled.MyLocation, contentDescription = null)
                Text(" Usar mi ubicación")
            }
            if (draft.locating) CircularProgressIndicator(Modifier.size(24.dp))
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Recibir avisos", fontWeight = FontWeight.SemiBold)
                Text("Te avisamos cuando se confirme un incidente cerca.", style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
            }
            Switch(checked = draft.recibirAvisos, onCheckedChange = viewModel::setDraftNotices)
        }
        draft.error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
        Button(
            onClick = viewModel::save,
            enabled = !draft.saving && !draft.locating,
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            colors = ButtonDefaults.buttonColors(containerColor = RutaSegura.Sign, contentColor = RutaSegura.OnSign),
        ) { Text(if (draft.saving) "Guardando…" else "Guardar lugar") }
        TextButton(onClick = viewModel::cancelAdd, modifier = Modifier.fillMaxWidth()) { Text("Cancelar") }
    }
}
