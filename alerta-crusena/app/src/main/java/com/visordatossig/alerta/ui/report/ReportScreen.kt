package com.visordatossig.alerta.ui.report

import android.Manifest
import android.content.Intent
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.LocationOn
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Warning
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
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import androidx.compose.runtime.LaunchedEffect
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.report.ReportMessages
import com.visordatossig.alerta.report.SafetyMessages
import com.visordatossig.alerta.report.SafetyNotice
import com.visordatossig.alerta.report.SubmitOutcome
import com.visordatossig.alerta.ui.theme.RutaSegura
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Reporte ciudadano (PT-23), pantalla completa sobre el modo Ciudadano. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ReportScreen(mapStyleUrl: String, onClose: () -> Unit, onOpenMyReports: () -> Unit, viewModel: ReportViewModel = hiltViewModel()) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    var camera by rememberSaveable { mutableStateOf(false) }
    val cameraPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted -> camera = granted }
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { viewModel.locate() }

    if (camera) {
        BackHandler { camera = false }
        CameraCapture(onCaptured = { camera = false; viewModel.onPhotoCaptured(it) }, onCancel = { camera = false })
        return
    }

    val step = ui.step
    val context = LocalContext.current
    // Al llegar al formulario se pide el permiso de ubicación una vez (el GPS es la ubicación por defecto).
    LaunchedEffect(step == ReportStep.Form) {
        if (step == ReportStep.Form && ui.location == null && !context.hasLocationPermission()) locationPermission.launch(LOCATION_PERMISSIONS)
    }
    BackHandler(enabled = step == ReportStep.Form || step == ReportStep.Type || step == ReportStep.Safety) { viewModel.back() }

    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text(if (step == ReportStep.Done) "Reporte" else "Reportá lo que pasa en tu calle") },
            navigationIcon = {
                if (step == ReportStep.Form || step == ReportStep.Type || step == ReportStep.Safety) {
                    IconButton(onClick = viewModel::back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver") }
                }
            },
            actions = { IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Cerrar el reporte") } },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = RutaSegura.Sign,
                titleContentColor = RutaSegura.OnSign,
                navigationIconContentColor = RutaSegura.OnSign,
                actionIconContentColor = RutaSegura.OnSign,
            ),
        )
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            when (step) {
                ReportStep.Category -> CategoryStep(ui, onRetry = viewModel::loadCatalog, onChoose = viewModel::chooseCategory)
                ReportStep.Safety -> SafetyNoticeCard(ui.notice!!, onContinue = viewModel::acknowledgeSafety)
                ReportStep.Type -> TypeStep(ui.categoria!!, onChoose = viewModel::chooseType)
                ReportStep.Form -> FormStep(
                    ui = ui,
                    mapStyleUrl = mapStyleUrl,
                    onLocate = { locationPermission.launch(LOCATION_PERMISSIONS) },
                    onMapMoved = { viewModel.setLocation(it.center) },
                    onTakePhoto = { cameraPermission.launch(Manifest.permission.CAMERA) },
                    onRemovePhoto = viewModel::removePhoto,
                    onDescription = viewModel::setDescription,
                    onSubmit = viewModel::submit,
                )
                ReportStep.Done -> DoneStep(ui.result!!, onMyReports = onOpenMyReports, onNew = viewModel::reset, onClose = onClose)
            }
        }
    }
}

@Composable
private fun Heading(text: String) {
    Text(text, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold, modifier = Modifier.semantics { heading() })
}

@Composable
private fun CategoryStep(ui: ReportUi, onRetry: () -> Unit, onChoose: (CategoriaIncidente) -> Unit) {
    Heading("¿Qué pasó? Elegí una categoría")
    when {
        ui.catalogLoading -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            CircularProgressIndicator(Modifier.size(24.dp))
            Text("Cargando las categorías…")
        }
        ui.catalogError != null -> {
            Text(ui.catalogError, color = MaterialTheme.colorScheme.error)
            Button(onClick = onRetry) { Text("Volver a intentar") }
        }
        else -> ui.catalog?.categorias.orEmpty().filter { it.tipos.isNotEmpty() }.forEach { categoria ->
            ChoiceCard(
                title = categoria.nombre,
                subtitle = categoria.tipos.joinToString(", ") { it.nombre },
                warning = categoria.categoria == com.visordatossig.alerta.report.CATEGORIA_RIESGO,
                onClick = { onChoose(categoria) },
            )
        }
    }
}

@Composable
private fun TypeStep(categoria: CategoriaIncidente, onChoose: (TipoIncidente) -> Unit) {
    Heading(categoria.nombre)
    Text("Elegí el tipo de incidente.", color = MaterialTheme.colorScheme.onSurfaceVariant)
    categoria.tipos.forEach { tipo ->
        ChoiceCard(
            title = tipo.nombre,
            subtitle = if (tipo.restriccionRuteo != null && tipo.restriccionRuteo != "Ninguna") "Si se confirma, la ruta segura lo evita." else null,
            warning = false,
            onClick = { onChoose(tipo) },
        )
    }
}

@Composable
private fun ChoiceCard(title: String, subtitle: String?, warning: Boolean, onClick: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = if (warning) RutaSegura.BadSoft else RutaSegura.Card,
        border = BorderStroke(1.dp, if (warning) RutaSegura.Bad else RutaSegura.Line),
        modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp).clickable(role = Role.Button, onClick = onClick),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            subtitle?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = RutaSegura.Muted) }
        }
    }
}

/** Aviso de seguridad de Riesgo (§3.1, V28): números solo si la API los marcó verificados (P13). */
@Composable
fun SafetyNoticeCard(notice: SafetyNotice, onContinue: () -> Unit) {
    val context = LocalContext.current
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = RutaSegura.Warn,
        border = BorderStroke(2.dp, RutaSegura.Ink),
        modifier = Modifier.fillMaxWidth().testTag("aviso-seguridad"),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Icon(Icons.Filled.Warning, contentDescription = null, tint = RutaSegura.OnWarn)
                Text("Aviso de seguridad", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, color = RutaSegura.OnWarn)
            }
            Text(notice.text, style = MaterialTheme.typography.bodyLarge, color = RutaSegura.OnWarn)
            if (notice.numbers.isNotEmpty()) {
                notice.numbers.forEach { n ->
                    TextButton(onClick = { context.startActivity(Intent(Intent.ACTION_DIAL, Uri.parse("tel:${n.numero}"))) }) {
                        Text(listOfNotNull(n.nombre, n.numero).joinToString(": "), color = RutaSegura.OnWarn, fontWeight = FontWeight.Bold)
                    }
                }
            } else {
                Text(SafetyMessages.NUMBERS_PENDING, style = MaterialTheme.typography.bodyMedium, color = RutaSegura.OnWarn)
            }
        }
    }
    Button(onClick = onContinue, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Entendido, seguir con el reporte") }
}

@Composable
private fun FormStep(
    ui: ReportUi,
    mapStyleUrl: String,
    onLocate: () -> Unit,
    onMapMoved: (MapCamera) -> Unit,
    onTakePhoto: () -> Unit,
    onRemovePhoto: () -> Unit,
    onDescription: (String) -> Unit,
    onSubmit: () -> Unit,
) {
    var focus by remember { mutableStateOf<MapFocus?>(null) }
    var lastGps by remember { mutableStateOf<com.visordatossig.alerta.route.LatLon?>(null) }
    var pickOnMap by rememberSaveable { mutableStateOf(false) }
    // Cuando llega el GPS, el mapa se centra ahí; después la persona lo ajusta moviendo el mapa.
    if (!ui.locating && ui.location != null && lastGps == null) {
        lastGps = ui.location
        focus = MapFocus.Point(ui.location, 17.0)
    }

    Heading(ui.tipo!!.nombre)
    Text("Ubicación", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
    if (ui.location != null || pickOnMap) {
        Box(Modifier.fillMaxWidth().height(240.dp)) {
            AlertaMap(
                styleUrl = mapStyleUrl,
                modifier = Modifier.fillMaxSize(),
                initialCamera = ui.location?.let { MapCamera(it, 17.0) },
                focus = focus,
                onUserCameraIdle = onMapMoved,
            )
            Icon(
                Icons.Filled.LocationOn,
                contentDescription = "Punto del incidente",
                tint = RutaSegura.Haz,
                modifier = Modifier.align(Alignment.Center).size(40.dp).padding(bottom = 20.dp),
            )
        }
        Text(
            if (ui.location == null) "Mové el mapa hasta el lugar del incidente." else "Mové el mapa para ajustar el punto.",
            style = MaterialTheme.typography.bodyMedium,
            color = RutaSegura.Muted,
        )
    } else if (ui.locating) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            CircularProgressIndicator(Modifier.size(24.dp))
            Text("Buscando tu ubicación…")
        }
    }
    ui.locationMessage?.let { Text(it, color = MaterialTheme.colorScheme.error) }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedButton(onClick = { lastGps = null; onLocate() }, enabled = !ui.locating) {
            Icon(Icons.Filled.MyLocation, contentDescription = null)
            Text(" Usar mi ubicación")
        }
        if (ui.location == null && !pickOnMap) OutlinedButton(onClick = { pickOnMap = true }) { Text("Elegir en el mapa") }
    }

    Text("Foto (opcional)", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
    when {
        ui.processingPhoto -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            CircularProgressIndicator(Modifier.size(24.dp))
            Text("Preparando la foto…")
        }
        ui.photoPath != null -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Thumbnail(ui.photoPath)
            TextButton(onClick = onRemovePhoto) { Text("Quitar foto") }
        }
        else -> OutlinedButton(onClick = onTakePhoto) {
            Icon(Icons.Filled.PhotoCamera, contentDescription = null)
            Text(" Sacar foto")
        }
    }
    ui.photoError?.let { Text(it, color = MaterialTheme.colorScheme.error) }

    OutlinedTextField(
        value = ui.descripcion,
        onValueChange = onDescription,
        label = { Text("Descripción (opcional)") },
        placeholder = { Text("Por ejemplo: «el agua cubre los dos carriles»") },
        supportingText = { Text("${ui.descripcion.length}/${ReportMessages.MAX_DESCRIPTION}") },
        minLines = 3,
        modifier = Modifier.fillMaxWidth(),
    )
    Text(
        "Tu reporte lo revisa una persona antes de publicarse. La foto se envía sin datos de ubicación (EXIF).",
        style = MaterialTheme.typography.bodyMedium,
        color = RutaSegura.Muted,
    )
    ui.error?.let { Text(it, color = MaterialTheme.colorScheme.error, modifier = Modifier.testTag("error-reporte")) }
    Button(
        onClick = onSubmit,
        enabled = ui.canSubmit,
        modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
        colors = ButtonDefaults.buttonColors(containerColor = RutaSegura.Haz),
    ) { Text(if (ui.submitting) "Enviando…" else "Enviar reporte", style = MaterialTheme.typography.titleMedium) }
}

@Composable
private fun Thumbnail(path: String) {
    val bitmap by produceState<ImageBitmap?>(null, path) {
        value = withContext(Dispatchers.IO) {
            runCatching { BitmapFactory.decodeFile(path, BitmapFactory.Options().apply { inSampleSize = 8 })?.asImageBitmap() }.getOrNull()
        }
    }
    bitmap?.let {
        Image(it, contentDescription = "Foto del reporte", contentScale = ContentScale.Crop, modifier = Modifier.size(96.dp))
    }
}

@Composable
private fun DoneStep(result: SubmitOutcome, onMyReports: () -> Unit, onNew: () -> Unit, onClose: () -> Unit) {
    val clipboard = LocalClipboardManager.current
    when (result) {
        is SubmitOutcome.Sent -> {
            Heading("Recibido")
            Text("Tu código de seguimiento", color = RutaSegura.Muted)
            Text(result.codigoSeguimiento, style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold, modifier = Modifier.testTag("codigo-seguimiento"))
            TextButton(onClick = { clipboard.setText(AnnotatedString(result.codigoSeguimiento)) }) { Text("Copiar código") }
            Text("Tu reporte lo revisa una persona antes de publicarse. Mientras tanto no aparece en el mapa.")
        }
        is SubmitOutcome.Queued -> {
            Heading("Pendiente de envío")
            Text(ReportMessages.QUEUED)
            Text(result.reason, style = MaterialTheme.typography.bodyMedium, color = RutaSegura.Muted)
        }
        is SubmitOutcome.Rejected -> Unit
    }
    Button(onClick = onMyReports, modifier = Modifier.fillMaxWidth()) { Text("Ver mis reportes") }
    OutlinedButton(onClick = onNew, modifier = Modifier.fillMaxWidth()) { Text("Nuevo reporte") }
    TextButton(onClick = onClose, modifier = Modifier.fillMaxWidth()) { Text("Volver al mapa") }
}
