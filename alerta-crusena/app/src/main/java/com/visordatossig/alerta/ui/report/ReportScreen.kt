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
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.LocationOn
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.TouchApp
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.report.CATEGORIA_RIESGO
import com.visordatossig.alerta.report.ReportMessages
import com.visordatossig.alerta.report.SafetyMessages
import com.visordatossig.alerta.report.SafetyNotice
import com.visordatossig.alerta.report.SubmitOutcome
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.ui.components.AlertaBanner
import com.visordatossig.alerta.ui.components.AlertaShapes
import com.visordatossig.alerta.ui.components.AlertaTopBar
import com.visordatossig.alerta.ui.components.BannerKind
import com.visordatossig.alerta.ui.components.CategoriaBadge
import com.visordatossig.alerta.ui.components.CategoriaColores
import com.visordatossig.alerta.ui.components.GlassPanel
import com.visordatossig.alerta.ui.components.MonoStyle
import com.visordatossig.alerta.ui.components.SectionLabel
import com.visordatossig.alerta.ui.components.SegmentedTwo
import com.visordatossig.alerta.ui.components.StatusPill
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.Locale

/**
 * Reporte ciudadano (PT-23) con el diseño 02 «Nuevo reporte» del 01 «Radar de calle» (S22): tipos del catálogo en
 * fichas, «GPS + cámara» o «Tocar el mapa», foto opcional, descripción con contador, avisos «Pendiente de envío» y de
 * error, y «Enviar reporte». Mismo comportamiento y misma API que antes. [preselectTipo]: tipo elegido manteniendo
 * presionado «Reportar»; se aplica una vez y se avisa con [onPreselectHandled].
 */
@Composable
fun ReportScreen(
    mapStyleUrl: String,
    onClose: () -> Unit,
    onOpenMyReports: () -> Unit,
    preselectTipo: Int? = null,
    onPreselectHandled: () -> Unit = {},
    viewModel: ReportViewModel = hiltViewModel(),
) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    var camera by rememberSaveable { mutableStateOf(false) }
    val cameraPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted -> camera = granted }
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { viewModel.locate() }
    val handled by rememberUpdatedState(onPreselectHandled)
    LaunchedEffect(preselectTipo) {
        preselectTipo?.let {
            viewModel.preselect(it)
            handled()
        }
    }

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
    val inFlow = step == ReportStep.Form || step == ReportStep.Type || step == ReportStep.Safety
    BackHandler(enabled = inFlow) { viewModel.back() }

    Column(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        AlertaTopBar(
            title = if (step == ReportStep.Done) "Reporte" else "Nuevo reporte",
            onBack = if (inFlow) viewModel::back else onClose,
            backLabel = if (inFlow) "Volver" else "Volver al radar",
            trailing = {
                if (inFlow) IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Cerrar el reporte") }
            },
        )
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).imePadding().padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            when (step) {
                ReportStep.Category -> CategoryStep(ui, onRetry = viewModel::loadCatalog, onChoose = viewModel::chooseCategory)
                ReportStep.Safety -> SafetyNoticeCard(ui.notice!!, onContinue = viewModel::acknowledgeSafety)
                ReportStep.Type -> TypeStep(ui.categoria!!, onChoose = viewModel::chooseType)
                ReportStep.Form -> FormStep(
                    ui = ui,
                    mapStyleUrl = mapStyleUrl,
                    onChooseType = viewModel::chooseType,
                    onLocate = { locationPermission.launch(LOCATION_PERMISSIONS) },
                    onMapMoved = { viewModel.setLocation(it.center) },
                    onMapTapped = viewModel::setLocation,
                    onTakePhoto = { cameraPermission.launch(Manifest.permission.CAMERA) },
                    onRemovePhoto = viewModel::removePhoto,
                    onDescription = viewModel::setDescription,
                    onSubmit = viewModel::submit,
                )
                ReportStep.Done -> DoneStep(ui.result!!, onMyReports = onOpenMyReports, onNew = viewModel::reset, onClose = onClose)
            }
            Spacer(Modifier.height(8.dp))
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
            CircularProgressIndicator(Modifier.size(24.dp), strokeWidth = 2.dp)
            Text("Cargando las categorías…")
        }
        ui.catalogError != null -> {
            AlertaBanner(BannerKind.Error, icon = Icons.Filled.ErrorOutline, title = "No se pudieron cargar las categorías.", body = ui.catalogError)
            Button(onClick = onRetry, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Volver a intentar") }
        }
        else -> {
            val categorias = ui.catalog?.categorias.orEmpty().filter { it.tipos.isNotEmpty() }
            if (categorias.isEmpty()) Text("El catálogo no tiene tipos para reportar ahora.", color = MaterialTheme.colorScheme.onSurfaceVariant)
            categorias.forEach { categoria ->
                ChoiceCard(
                    categoria = categoria.categoria,
                    title = categoria.nombre,
                    subtitle = categoria.tipos.joinToString(", ") { it.nombre },
                    warning = categoria.categoria == CATEGORIA_RIESGO,
                    onClick = { onChoose(categoria) },
                )
            }
        }
    }
}

@Composable
private fun TypeStep(categoria: CategoriaIncidente, onChoose: (TipoIncidente) -> Unit) {
    Heading(categoria.nombre)
    Text("Elegí el tipo de incidente.", color = MaterialTheme.colorScheme.onSurfaceVariant)
    categoria.tipos.forEach { tipo ->
        ChoiceCard(
            categoria = categoria.categoria,
            title = tipo.nombre,
            subtitle = if (tipo.restriccionRuteo != null && tipo.restriccionRuteo != "Ninguna") "Si se confirma, la ruta segura lo evita." else null,
            warning = false,
            onClick = { onChoose(tipo) },
        )
    }
}

@Composable
private fun ChoiceCard(categoria: String, title: String, subtitle: String?, warning: Boolean, onClick: () -> Unit) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = AlertaShapes.Panel,
        color = if (warning) colors.peligroSuave else colors.panel,
        contentColor = if (warning) colors.onPeligroSuave else scheme.onSurface,
        border = BorderStroke(1.dp, if (warning) scheme.error else colors.panelBorde),
        modifier = Modifier.fillMaxWidth().heightIn(min = 64.dp),
    ) {
        Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            CategoriaBadge(categoria)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                subtitle?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = if (warning) colors.onPeligroSuave else scheme.onSurfaceVariant) }
            }
        }
    }
}

/** Aviso de seguridad de Riesgo (§3.1, V28): números solo si la API los marcó verificados (P13). */
@Composable
fun SafetyNoticeCard(notice: SafetyNotice, onContinue: () -> Unit) {
    val context = LocalContext.current
    val colors = LocalAlertaColors.current
    Surface(
        shape = AlertaShapes.Panel,
        color = colors.aviso,
        contentColor = colors.onAviso,
        border = BorderStroke(2.dp, colors.avisoBorde),
        modifier = Modifier.fillMaxWidth().testTag("aviso-seguridad"),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Icon(Icons.Filled.Warning, contentDescription = null)
                Text("Aviso de seguridad", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, modifier = Modifier.semantics { heading() })
            }
            Text(notice.text, style = MaterialTheme.typography.bodyLarge)
            if (notice.numbers.isNotEmpty()) {
                notice.numbers.forEach { n ->
                    TextButton(onClick = { context.startActivity(Intent(Intent.ACTION_DIAL, Uri.parse("tel:${n.numero}"))) }) {
                        Text(listOfNotNull(n.nombre, n.numero).joinToString(": "), color = colors.onAviso, fontWeight = FontWeight.Bold)
                    }
                }
            } else {
                Text(SafetyMessages.NUMBERS_PENDING, style = MaterialTheme.typography.bodyMedium)
            }
        }
    }
    Button(onClick = onContinue, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), shape = AlertaShapes.Control) {
        Text("Entendido, seguir con el reporte", fontWeight = FontWeight.Bold)
    }
}

/** Fichas de tipo (`.chips` del 01): cambiar de tipo dentro de la misma categoría sin volver atrás. */
@Composable
private fun TypeChips(categoria: CategoriaIncidente, selected: TipoIncidente, onChoose: (TipoIncidente) -> Unit) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val tint = CategoriaColores.color(categoria.categoria, colors.oscuro)
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        categoria.tipos.forEach { tipo ->
            val on = tipo.idTipo == selected.idTipo
            Row(
                Modifier
                    .heightIn(min = 48.dp)
                    .clip(AlertaShapes.Control)
                    .background(if (on) colors.reporte.copy(alpha = 0.16f) else colors.panel)
                    .border(1.dp, if (on) colors.reporte else colors.panelBorde, AlertaShapes.Control)
                    .clickable(role = Role.RadioButton, onClick = { if (!on) onChoose(tipo) })
                    .semantics { this.selected = on }
                    .padding(horizontal = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(CategoriaColores.icono(categoria.categoria), contentDescription = null, tint = if (on) colors.reporte else tint, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text(tipo.nombre, fontWeight = if (on) FontWeight.Bold else FontWeight.Normal, color = scheme.onSurface)
            }
        }
    }
}

@Composable
private fun FormStep(
    ui: ReportUi,
    mapStyleUrl: String,
    onChooseType: (TipoIncidente) -> Unit,
    onLocate: () -> Unit,
    onMapMoved: (MapCamera) -> Unit,
    onMapTapped: (LatLon) -> Unit,
    onTakePhoto: () -> Unit,
    onRemovePhoto: () -> Unit,
    onDescription: (String) -> Unit,
    onSubmit: () -> Unit,
) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    var focus by remember { mutableStateOf<MapFocus?>(null) }
    var lastGps by remember { mutableStateOf<LatLon?>(null) }
    /** 0 = «GPS + cámara», 1 = «Tocar el mapa». */
    var mode by rememberSaveable { mutableIntStateOf(0) }
    // Cuando llega el GPS, el mapa se centra ahí; después la persona lo ajusta moviendo el mapa.
    if (!ui.locating && ui.location != null && lastGps == null) {
        lastGps = ui.location
        focus = MapFocus.Point(ui.location, 17.0)
    }
    val categoria = ui.categoria!!
    val tipo = ui.tipo!!

    SectionLabel(categoria.nombre)
    TypeChips(categoria, tipo, onChooseType)

    SegmentedTwo(
        options = listOf("GPS + cámara" to Icons.Filled.MyLocation, "Tocar el mapa" to Icons.Filled.TouchApp),
        selected = mode,
        onSelect = { chosen ->
            mode = chosen
            if (chosen == 0) {
                lastGps = null
                onLocate()
            }
        },
    )

    val showMap = ui.location != null || mode == 1
    Box(
        Modifier
            .fillMaxWidth()
            .height(280.dp)
            .clip(RoundedCornerShape(22.dp))
            .background(colors.fondoMapa)
            .border(1.dp, colors.panelBorde, RoundedCornerShape(22.dp)),
    ) {
        if (showMap) {
            AlertaMap(
                styleUrl = mapStyleUrl,
                modifier = Modifier.fillMaxSize(),
                attributionPadding = Modifier.padding(bottom = 64.dp),
                initialCamera = ui.location?.let { MapCamera(it, 17.0) },
                focus = focus,
                onUserCameraIdle = onMapMoved,
                onMapClick = if (mode == 1) { point ->
                    onMapTapped(point)
                    focus = MapFocus.Point(point, 17.0)
                } else null,
            )
            if (ui.location != null) {
                Icon(
                    Icons.Filled.LocationOn,
                    contentDescription = "Punto del incidente",
                    tint = colors.reporte,
                    modifier = Modifier.align(Alignment.Center).size(44.dp).padding(bottom = 22.dp),
                )
            }
            GlassPanel(Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(10.dp)) {
                Column(Modifier.padding(horizontal = 12.dp, vertical = 8.dp).semantics { liveRegion = LiveRegionMode.Polite }) {
                    SectionLabel(if (mode == 0) "Ubicación por GPS" else "Ubicación en el mapa", color = scheme.primary)
                    Text(
                        ui.location?.let { "%.5f, %.5f".format(Locale.ROOT, it.lat, it.lon) }
                            ?: "Tocá el mapa o movelo hasta el lugar del incidente.",
                        style = if (ui.location != null) MonoStyle.merge(MaterialTheme.typography.bodySmall) else MaterialTheme.typography.bodySmall,
                    )
                }
            }
        } else {
            Column(
                Modifier.align(Alignment.Center).padding(20.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                if (ui.locating) {
                    CircularProgressIndicator(Modifier.size(28.dp), strokeWidth = 2.dp)
                    Text("Buscando tu ubicación…")
                } else {
                    Icon(Icons.Filled.MyLocation, contentDescription = null, tint = scheme.onSurfaceVariant, modifier = Modifier.size(32.dp))
                    Text("Indicá dónde está el incidente.", textAlign = TextAlign.Center)
                    OutlinedButton(onClick = { lastGps = null; onLocate() }, shape = AlertaShapes.Control) { Text("Usar mi ubicación") }
                }
            }
        }
    }
    Text(
        when {
            ui.location == null && mode == 1 -> "Tocá el mapa para marcar el lugar; podés moverlo para ajustarlo."
            mode == 1 -> "Tocá otro punto o mové el mapa para ajustar el lugar."
            else -> "Mové el mapa para ajustar el punto."
        },
        style = MaterialTheme.typography.bodySmall,
        color = scheme.onSurfaceVariant,
    )
    ui.locationMessage?.let { AlertaBanner(BannerKind.Aviso, icon = Icons.Filled.MyLocation, body = it) }

    // Foto opcional
    when {
        ui.processingPhoto -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp)
            Text("Preparando la foto…")
        }
        ui.photoPath != null -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Thumbnail(ui.photoPath)
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                StatusPill("Foto lista · sin datos de ubicación", colors.exitoSuave, colors.exito, colors.exito, icon = Icons.Filled.CheckCircle)
                TextButton(onClick = onRemovePhoto) { Text("Quitar foto") }
            }
        }
        else -> OutlinedButton(onClick = onTakePhoto, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) {
            Icon(Icons.Filled.PhotoCamera, contentDescription = null)
            Spacer(Modifier.width(8.dp))
            Text("Tomar foto (opcional)")
        }
    }
    ui.photoError?.let { Text(it, color = scheme.error) }

    OutlinedTextField(
        value = ui.descripcion,
        onValueChange = onDescription,
        label = { Text("Descripción (opcional)") },
        placeholder = { Text("Por ejemplo: «el agua cubre los dos carriles»") },
        supportingText = {
            Row(Modifier.fillMaxWidth()) {
                Text("Contá lo que ves, sin datos personales.", modifier = Modifier.weight(1f))
                Text(ReportCopy.contador(ui.descripcion), style = MonoStyle.merge(MaterialTheme.typography.labelSmall))
            }
        },
        minLines = 3,
        shape = AlertaShapes.Control,
        modifier = Modifier.fillMaxWidth(),
    )

    ui.error?.let { message ->
        AlertaBanner(
            BannerKind.Error,
            Modifier.testTag("error-reporte").semantics { liveRegion = LiveRegionMode.Assertive },
            icon = Icons.Filled.ErrorOutline,
            title = "No se pudo enviar el reporte.",
            body = "$message Tus datos siguen acá: podés reintentar sin volver a escribir nada.",
        )
    }
    if (ui.location == null && !ui.locating) {
        Text("Indicá la ubicación para poder enviar el reporte.", color = scheme.error, style = MaterialTheme.typography.bodySmall)
    }
    Button(
        onClick = onSubmit,
        enabled = ui.canSubmit,
        modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
        shape = AlertaShapes.Control,
    ) {
        if (ui.submitting) {
            CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = scheme.onPrimary)
            Spacer(Modifier.width(10.dp))
        }
        Text(
            when {
                ui.submitting -> "Enviando…"
                ui.error != null -> "Reintentar envío"
                else -> "Enviar reporte"
            },
            style = MaterialTheme.typography.titleMedium,
            fontWeight = FontWeight.Bold,
        )
    }
    Text(
        "No se publica nada hasta que una persona del equipo lo valide. La foto se envía sin datos de ubicación (EXIF).",
        style = MaterialTheme.typography.bodySmall,
        color = scheme.onSurfaceVariant,
        textAlign = TextAlign.Center,
        modifier = Modifier.fillMaxWidth(),
    )
}

@Composable
private fun Thumbnail(path: String) {
    val bitmap by produceState<ImageBitmap?>(null, path) {
        value = withContext(Dispatchers.IO) {
            runCatching { BitmapFactory.decodeFile(path, BitmapFactory.Options().apply { inSampleSize = 8 })?.asImageBitmap() }.getOrNull()
        }
    }
    bitmap?.let {
        Image(
            it,
            contentDescription = "Foto del reporte",
            contentScale = ContentScale.Crop,
            modifier = Modifier.size(96.dp).clip(RoundedCornerShape(14.dp)),
        )
    }
}

@Composable
private fun DoneStep(result: SubmitOutcome, onMyReports: () -> Unit, onNew: () -> Unit, onClose: () -> Unit) {
    val clipboard = LocalClipboardManager.current
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    var copied by remember { mutableStateOf(false) }
    when (result) {
        is SubmitOutcome.Sent -> Surface(
            shape = AlertaShapes.Panel,
            color = colors.panel,
            border = BorderStroke(1.dp, colors.panelBorde),
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Heading("Recibido")
                SectionLabel("Tu código de seguimiento")
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        result.codigoSeguimiento,
                        style = MonoStyle.merge(MaterialTheme.typography.headlineMedium),
                        fontWeight = FontWeight.Bold,
                        letterSpacing = 2.sp,
                        modifier = Modifier.weight(1f).testTag("codigo-seguimiento"),
                    )
                    IconButton(onClick = {
                        clipboard.setText(AnnotatedString(result.codigoSeguimiento))
                        copied = true
                    }) { Icon(Icons.Filled.ContentCopy, contentDescription = "Copiar código") }
                }
                val tono = tonoColores(TonoEstado.Aviso)
                StatusPill("Pendiente", tono.fondo, tono.texto, tono.borde)
                Text("Tu reporte lo revisa una persona antes de publicarse. Mientras tanto no aparece en el mapa.")
                if (copied) Text("Código copiado.", color = scheme.primary, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
            }
        }
        is SubmitOutcome.Queued -> AlertaBanner(
            BannerKind.Aviso,
            Modifier.semantics { liveRegion = LiveRegionMode.Polite },
            icon = Icons.Filled.Schedule,
            title = "Pendiente de envío",
            body = ReportMessages.QUEUED + " " + result.reason,
        )
        is SubmitOutcome.Rejected -> Unit
    }
    Button(onClick = onMyReports, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), shape = AlertaShapes.Control) { Text("Ver mis reportes", fontWeight = FontWeight.Bold) }
    OutlinedButton(onClick = onNew, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Nuevo reporte") }
    TextButton(onClick = onClose, modifier = Modifier.fillMaxWidth()) { Text("Volver al radar") }
}
