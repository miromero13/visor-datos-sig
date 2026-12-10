package com.visordatossig.alerta.ui.modes

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ListAlt
import androidx.compose.material.icons.filled.Campaign
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Navigation
import androidx.compose.material.icons.filled.Radar
import androidx.compose.material.icons.filled.Route
import androidx.compose.material.icons.filled.Thunderstorm
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.onLongClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.clima.ClimaTextos
import com.visordatossig.alerta.clima.RainBanner
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.route.RouteCard
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.ui.components.AlertaBanner
import com.visordatossig.alerta.ui.components.AlertaShapes
import com.visordatossig.alerta.ui.components.BannerKind
import com.visordatossig.alerta.ui.components.CategoriaBadge
import com.visordatossig.alerta.ui.components.CategoriaColores
import com.visordatossig.alerta.ui.components.MonoStyle
import com.visordatossig.alerta.ui.components.SectionLabel
import com.visordatossig.alerta.ui.components.StatusPill
import com.visordatossig.alerta.ui.components.rememberReducedMotion
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import kotlinx.coroutines.launch

/** Alto de la barra inferior del radar (01: 88 px). */
const val RADAR_BAR_DP = 88f

// ---------------------------------------------------------------- avisos

/** Aviso de un solo uso, sin conexión y error de incidentes, con el estado que ya tiene el ViewModel (sin horas inventadas). */
@Composable
internal fun RadarBanners(map: MapUi, onDismissNotice: () -> Unit, onRetry: () -> Unit) {
    val live = Modifier.semantics { liveRegion = LiveRegionMode.Polite }
    map.notice?.let { message ->
        AlertaBanner(BannerKind.Info, live, icon = Icons.Filled.Info, body = message, action = { BannerAction("Entendido", onDismissNotice) })
    }
    val error = map.incidentsError ?: return
    if (map.incidentsOffline) {
        AlertaBanner(
            BannerKind.Aviso, live, icon = Icons.Filled.CloudOff,
            title = "Sin conexión",
            body = if (map.incidents.isEmpty()) "No pudimos cargar los incidentes de esta zona." else "Se muestran los últimos incidentes cargados.",
            action = { BannerAction("Reintentar", onRetry) },
        )
    } else {
        AlertaBanner(
            BannerKind.Error, live, icon = Icons.Filled.ErrorOutline,
            title = "No se pudieron actualizar los incidentes.",
            body = error,
            action = { BannerAction("Reintentar", onRetry) },
        )
    }
}

/** Aviso de lluvia (`.rain` del 01) con los datos de `GET /api/public/clima/alerta` tal cual; sin barras por hora. */
@Composable
internal fun RainBannerView(rain: RainBanner, open: Boolean, onToggle: () -> Unit) {
    val colors = LocalAlertaColors.current
    val reduced = rememberReducedMotion()
    Surface(
        shape = AlertaShapes.Control,
        color = colors.aviso,
        contentColor = colors.onAviso,
        border = androidx.compose.foundation.BorderStroke(1.dp, colors.avisoBorde),
        modifier = Modifier
            .fillMaxWidth()
            .clickable(role = Role.Button, onClickLabel = if (open) "Ocultar el detalle de la lluvia" else "Ver el detalle de la lluvia", onClick = onToggle)
            .semantics { stateDescription = if (open) "Detalle abierto" else "Detalle cerrado" },
    ) {
        Column(Modifier.padding(horizontal = 12.dp, vertical = 8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Filled.Thunderstorm, contentDescription = null, modifier = Modifier.size(22.dp))
                Spacer(Modifier.width(10.dp))
                Column(Modifier.weight(1f)) {
                    Text(rain.titulo, fontWeight = FontWeight.Bold)
                    Text(rain.mensaje, style = MaterialTheme.typography.bodySmall, maxLines = if (open) Int.MAX_VALUE else 1)
                }
                Icon(if (open) Icons.Filled.ExpandLess else Icons.Filled.ExpandMore, contentDescription = null)
            }
            AnimatedVisibility(
                open,
                enter = if (reduced) EnterTransition.None else expandVertically(),
                exit = if (reduced) ExitTransition.None else shrinkVertically(),
            ) {
                Column(Modifier.padding(top = 8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    rain.lluvia?.let { Text(it, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold) }
                    rain.umbral?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                    Text(rain.fuente, style = MaterialTheme.typography.bodySmall)
                    if (rain.desactualizado) Text(ClimaTextos.DESACTUALIZADO, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Bold)
                    Text(listOfNotNull(ClimaTextos.APLICA, rain.atribucion).joinToString(" "), style = MaterialTheme.typography.labelSmall)
                }
            }
        }
    }
}

// ---------------------------------------------------------------- panel de incidentes

/** Panel deslizable (`.sheet` del 01): arrastrar el asa o tocarla cambia entre mínimo, mitad y completo. */
@Composable
internal fun IncidentSheet(
    size: SheetSize,
    fullDp: Float,
    onSize: (SheetSize) -> Unit,
    items: List<RadarItem>,
    loading: Boolean,
    selectedId: String?,
    onSelect: (RadarItem) -> Unit,
) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val density = LocalDensity.current
    val reduced = rememberReducedMotion()
    var drag by remember { mutableFloatStateOf(0f) }
    var dragging by remember { mutableStateOf(false) }
    val target = size.heightDp(fullDp)
    val height by animateFloatAsState(
        targetValue = (target + drag).coerceIn(SheetSize.PEEK_DP - 24f, fullDp),
        animationSpec = if (reduced || dragging) snap() else spring(dampingRatio = 0.85f, stiffness = 500f),
        label = "panel",
    )
    val dragState = rememberDraggableState { delta -> drag -= with(density) { delta.toDp().value } }
    Column(
        Modifier
            .fillMaxWidth()
            .height(height.dp)
            .clip(AlertaShapes.Sheet)
            .background(colors.panel)
            .border(1.dp, colors.panelBorde, AlertaShapes.Sheet)
    ) {
        val label = when (size) {
            SheetSize.Peek -> "mínimo"
            SheetSize.Half -> "mitad"
            SheetSize.Full -> "completo"
        }
        Column(
            Modifier
                .fillMaxWidth()
                .heightIn(min = 48.dp)
                .draggable(
                    state = dragState,
                    orientation = Orientation.Vertical,
                    onDragStarted = { dragging = true },
                    onDragStopped = {
                        dragging = false
                        onSize(SheetSize.snap(target + drag, fullDp))
                        drag = 0f
                    },
                )
                .clickable(role = Role.Button, onClickLabel = "Cambiar el tamaño del panel") { onSize(size.next()) }
                .semantics { contentDescription = "Panel de incidentes: $label" }
                .padding(top = 8.dp, bottom = 4.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Box(Modifier.size(width = 44.dp, height = 5.dp).clip(CircleShape).background(scheme.outline))
            Text(if (size == SheetSize.Full) "Contraer" else "Deslizá para ver más", style = MaterialTheme.typography.labelSmall, color = scheme.onSurfaceVariant)
        }
        Row(Modifier.fillMaxWidth().padding(horizontal = 18.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(
                if (loading) "Cargando incidentes…" else RadarModel.header(items.size),
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.weight(1f).semantics { heading(); liveRegion = LiveRegionMode.Polite },
            )
            if (!loading) SectionLabel("Vista del mapa")
        }
        when {
            loading -> Column(Modifier.padding(horizontal = 10.dp, vertical = 6.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                repeat(3) { Skeleton(Modifier.fillMaxWidth().height(60.dp), reduced) }
            }
            items.isEmpty() -> Column(Modifier.padding(horizontal = 22.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(RadarModel.EMPTY_TITLE, fontWeight = FontWeight.Bold)
                Text(RadarModel.EMPTY_BODY, color = scheme.onSurfaceVariant, style = MaterialTheme.typography.bodyMedium)
            }
            else -> LazyColumn(Modifier.fillMaxWidth().weight(1f), contentPadding = androidx.compose.foundation.layout.PaddingValues(start = 10.dp, end = 10.dp, bottom = 12.dp)) {
                items(items, key = { it.incident.id }) { item -> RadarRow(item, item.incident.id == selectedId) { onSelect(item) } }
            }
        }
    }
}

@Composable
private fun RadarRow(item: RadarItem, selected: Boolean, onClick: () -> Unit) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .background(if (selected) colors.acentoSuave else androidx.compose.ui.graphics.Color.Transparent)
            .then(if (selected) Modifier.border(1.dp, scheme.primary.copy(alpha = 0.5f), RoundedCornerShape(14.dp)) else Modifier)
            .clickable(role = Role.Button, onClickLabel = "Ver en el mapa", onClick = onClick)
            .semantics { this.selected = selected }
            .padding(horizontal = 8.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CategoriaBadge(item.incident.categoria)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(item.titulo, fontWeight = FontWeight.SemiBold, style = MaterialTheme.typography.bodyLarge)
            if (item.detalle.isNotBlank()) Text(item.detalle, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
        }
        item.distancia?.let {
            Spacer(Modifier.width(8.dp))
            Text(it, style = MonoStyle.merge(MaterialTheme.typography.labelMedium), color = scheme.onSurface, textAlign = TextAlign.End)
        }
    }
}

/** Fila de carga; con «reducir movimiento» queda fija. */
@Composable
private fun Skeleton(modifier: Modifier, reduced: Boolean) {
    val colors = LocalAlertaColors.current
    val alpha = if (reduced) 0.6f else {
        val t = rememberInfiniteTransition(label = "carga")
        t.animateFloat(0.35f, 0.8f, infiniteRepeatable(tween(900, easing = LinearEasing), RepeatMode.Reverse), label = "carga-alfa").value
    }
    Box(modifier.clip(RoundedCornerShape(14.dp)).background(MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = alpha)).border(1.dp, colors.panelBorde.copy(alpha = 0.4f), RoundedCornerShape(14.dp)))
}

// ---------------------------------------------------------------- ruta

/** Pestaña «Ruta» (`.rsheet` del 01) con el resultado real de la ruta segura. */
@Composable
internal fun RouteSheet(route: RouteUi, onSearch: () -> Unit, onRetry: () -> Unit, onClose: () -> Unit, onStartTrip: (() -> Unit)? = null) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val card = RouteCard.of(route.computing, route.outcome, route.destination?.label)
    Column(
        Modifier
            .fillMaxWidth()
            .clip(AlertaShapes.Sheet)
            .background(colors.panel)
            .border(1.dp, colors.panelBorde, AlertaShapes.Sheet)
            .padding(horizontal = 18.dp, vertical = 16.dp)
            .semantics { liveRegion = LiveRegionMode.Polite },
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (card == null) {
            Text("¿A dónde vas?", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold, modifier = Modifier.semantics { heading() })
            Text(
                "Buscá una dirección o uno de tus lugares. La ruta evita los tramos cortados que el equipo validó.",
                color = scheme.onSurfaceVariant,
                style = MaterialTheme.typography.bodyMedium,
            )
            Button(onClick = onSearch, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), shape = AlertaShapes.Control) {
                Text("Elegí tu destino", fontWeight = FontWeight.Bold)
            }
            return@Column
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                SectionLabel("Hasta")
                Text(route.destination?.label ?: "Destino", style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.SemiBold, maxLines = 2)
            }
            IconButton(onClick = onClose) { Icon(Icons.Filled.Close, contentDescription = "Quitar la ruta") }
        }
        when (card.kind) {
            RouteCard.Kind.Computing -> {
                Text(card.title, fontWeight = FontWeight.SemiBold)
                LinearProgressIndicator(Modifier.fillMaxWidth().clip(CircleShape))
            }
            RouteCard.Kind.Route -> {
                card.badge?.let { badge ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Icon(Icons.Filled.Route, contentDescription = null, tint = colors.reporte, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(badge, fontWeight = FontWeight.Bold, color = colors.reporte)
                    }
                }
                Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    card.eta?.let { Text(it, style = MonoStyle.merge(MaterialTheme.typography.headlineMedium), fontWeight = FontWeight.Bold) }
                    card.distance?.let { Text(it, color = scheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 4.dp)) }
                }
                card.warning?.let { warning ->
                    AlertaBanner(BannerKind.Aviso, icon = Icons.Filled.Info, body = warning)
                }
                card.detail?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant) }
                // S26: modo navegación para auto.
                onStartTrip?.let { start ->
                    Button(onClick = start, modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = AlertaShapes.Control) {
                        Icon(Icons.Filled.Navigation, contentDescription = null, modifier = Modifier.size(22.dp))
                        Spacer(Modifier.width(8.dp))
                        Text("Iniciar viaje", fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleMedium)
                    }
                }
            }
            RouteCard.Kind.NoRoute -> {
                card.badge?.let { StatusPill(it, colors.peligroSuave, colors.onPeligroSuave, scheme.error, icon = Icons.Filled.Close) }
                Text(card.title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
                card.detail?.let { Text(it, color = scheme.onSurfaceVariant, style = MaterialTheme.typography.bodyMedium) }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onSearch, modifier = Modifier.weight(1f).heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Cambiar destino") }
                    Button(onClick = onRetry, modifier = Modifier.weight(1f).heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Consultar de nuevo") }
                }
            }
            RouteCard.Kind.Problem -> {
                Text(card.title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, color = scheme.error)
                card.detail?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
                OutlinedButton(onClick = onSearch, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Cambiar destino") }
            }
            RouteCard.Kind.Error -> {
                AlertaBanner(BannerKind.Error, icon = Icons.Filled.ErrorOutline, title = card.title, body = card.detail)
                Button(onClick = onRetry, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Reintentar") }
            }
        }
        val outcome = route.outcome
        outcome?.offline?.let { offline ->
            Text(RouteMessages.OFFLINE, fontWeight = FontWeight.SemiBold, style = MaterialTheme.typography.bodySmall)
            RouteFormat.restrictionsAt(offline.restrictionsAt)?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
            Text(RouteMessages.OFFLINE_DETAIL, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
        }
        if (outcome?.osrmUnavailable == true && outcome !is com.visordatossig.alerta.route.RouteOutcome.Error) {
            Text(RouteMessages.OSRM_DOWN, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
        }
        RouteFormat.snapshot(outcome?.osmSnapshot)?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = scheme.onSurfaceVariant) }
    }
}

// ---------------------------------------------------------------- barra inferior y «Reportar»

/**
 * Barra inferior (`.nav` del 01): «Radar», «Ruta», el botón «Reportar» que sobresale y «Mis reportes». El alto incluye la
 * franja transparente donde sobresale el botón, así el toque también llega a esa parte.
 */
@Composable
internal fun RadarBottomBar(
    tab: RadarTab,
    onTab: (RadarTab) -> Unit,
    onReportTap: () -> Unit,
    onReportHold: () -> Unit,
    onMyReports: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Box(modifier.fillMaxWidth().height((RADAR_BAR_DP + HOLD_OVERHANG_DP).dp)) {
        Row(
            Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .height(RADAR_BAR_DP.dp)
                .background(scheme.background)
                .border(width = 1.dp, color = colors.panelBorde, shape = androidx.compose.ui.graphics.RectangleShape)
                .padding(horizontal = 10.dp, vertical = 8.dp),
            verticalAlignment = Alignment.Top,
        ) {
            BarTab("Radar", Icons.Filled.Radar, tab == RadarTab.Radar, Modifier.weight(1f)) { onTab(RadarTab.Radar) }
            BarTab("Ruta", Icons.Filled.Route, tab == RadarTab.Ruta, Modifier.weight(1f)) { onTab(RadarTab.Ruta) }
            Spacer(Modifier.width(110.dp))
            BarTab("Mis reportes", Icons.AutoMirrored.Filled.ListAlt, false, Modifier.weight(1f), onMyReports)
        }
        HoldToReport(onTap = onReportTap, onHold = onReportHold, modifier = Modifier.align(Alignment.TopCenter))
    }
}

/** Cuánto sobresale «Reportar» por encima de la barra. */
private const val HOLD_OVERHANG_DP = 30f

@Composable
private fun BarTab(label: String, icon: ImageVector, current: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val tint = if (current) scheme.primary else scheme.onSurfaceVariant
    Column(
        modifier
            .heightIn(min = 56.dp)
            .clip(RoundedCornerShape(12.dp))
            .clickable(role = Role.Tab, onClick = onClick)
            .semantics { selected = current },
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(3.dp, Alignment.CenterVertically),
    ) {
        Icon(icon, contentDescription = null, tint = tint)
        Text(label, color = tint, style = MaterialTheme.typography.labelMedium, fontWeight = if (current) FontWeight.Bold else FontWeight.Normal)
        Box(Modifier.size(width = 18.dp, height = 3.dp).clip(CircleShape).background(if (current) scheme.primary else androidx.compose.ui.graphics.Color.Transparent))
    }
}

/** Resultado de una presión sobre «Reportar». */
private enum class Press { Released, Cancelled }

/**
 * Botón naranja de 86 dp (`.hold` del 01): un toque abre el reporte de siempre; mantenerlo [ReportPicker.HOLD_MS] llena
 * el anillo y abre el selector de tipos. Con TalkBack: «Reportar» y la acción larga «Elegir el tipo».
 */
@Composable
internal fun HoldToReport(onTap: () -> Unit, onHold: () -> Unit, modifier: Modifier = Modifier) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val haptics = LocalHapticFeedback.current
    val scope = rememberCoroutineScope()
    val progress = remember { Animatable(0f) }
    var pressed by remember { mutableStateOf(false) }
    val ring = scheme.primary
    Box(
        modifier
            .size(98.dp)
            .scale(if (pressed) 0.97f else 1f)
            .pointerInput(Unit) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false)
                    pressed = true
                    val fill = scope.launch {
                        progress.snapTo(0f)
                        progress.animateTo(1f, tween(ReportPicker.HOLD_MS.toInt(), easing = LinearEasing))
                    }
                    val ended = withTimeoutOrNull(ReportPicker.HOLD_MS) { if (waitForUpOrCancellation() != null) Press.Released else Press.Cancelled }
                    fill.cancel()
                    when (ended) {
                        Press.Released -> onTap()
                        Press.Cancelled -> Unit
                        null -> {
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                            onHold()
                            waitForUpOrCancellation()
                        }
                    }
                    pressed = false
                    scope.launch { progress.snapTo(0f) }
                }
            }
            .semantics {
                role = Role.Button
                contentDescription = "Reportar un incidente. Mantené presionado para elegir el tipo."
                onClick(label = "Reportar") { onTap(); true }
                onLongClick(label = "Elegir el tipo") { onHold(); true }
            },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val stroke = 5.dp.toPx()
            drawArc(
                color = ring,
                startAngle = -90f,
                sweepAngle = 360f * progress.value,
                useCenter = false,
                topLeft = Offset(stroke / 2, stroke / 2),
                size = Size(size.width - stroke, size.height - stroke),
                style = Stroke(width = stroke, cap = StrokeCap.Round),
            )
        }
        Box(
            Modifier
                .size(86.dp)
                .clip(CircleShape)
                .background(scheme.background)
                .padding(5.dp)
                .clip(CircleShape)
                .background(Brush.radialGradient(listOf(colors.reporte.copy(alpha = 0.82f), colors.reporte))),
            contentAlignment = Alignment.Center,
        ) {
            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                Icon(Icons.Filled.Campaign, contentDescription = null, tint = colors.onReporte, modifier = Modifier.size(26.dp))
                Text("REPORTAR", color = colors.onReporte, fontSize = 11.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.4.sp)
            }
        }
    }
}

// ---------------------------------------------------------------- selector de tipos

/** Selector de «Reportar» (`.picker` del 01) con los tipos reales del catálogo, agrupados por categoría. */
@Composable
internal fun TypePicker(ui: PickerUi, onPick: (TipoIncidente) -> Unit, onRetry: () -> Unit, onClose: () -> Unit) {
    BackHandler(onBack = onClose)
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val reduced = rememberReducedMotion()
    val appear = remember { Animatable(if (reduced) 1f else 0f) }
    LaunchedEffect(Unit) { if (!reduced) appear.animateTo(1f, tween(220)) }
    Box(
        Modifier
            .fillMaxSize()
            .background(scheme.background.copy(alpha = 0.94f))
            // Absorbe los toques: el mapa de abajo no se mueve mientras el selector está abierto.
            .pointerInput(Unit) { detectTapGestures { } }
            .graphicsLayer {
                alpha = appear.value
                val s = 0.94f + 0.06f * appear.value
                scaleX = s
                scaleY = s
            }
    ) {
        Column(Modifier.fillMaxSize().padding(horizontal = 16.dp).padding(top = 24.dp, bottom = 120.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(
                ReportPicker.TITLE,
                style = MaterialTheme.typography.headlineSmall,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth().semantics { heading() },
            )
            Text(ReportPicker.SUBTITLE, color = scheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
            when {
                ui.loading -> Box(Modifier.fillMaxWidth().padding(top = 24.dp), contentAlignment = Alignment.Center) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp)
                        Text("Cargando los tipos…")
                    }
                }
                ui.error != null -> {
                    AlertaBanner(BannerKind.Error, icon = Icons.Filled.ErrorOutline, title = "No se pudieron cargar los tipos.", body = ui.error)
                    Button(onClick = onRetry, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Volver a intentar") }
                }
                ui.sections.isEmpty() -> Text("El catálogo no tiene tipos para reportar ahora.", color = scheme.onSurfaceVariant)
                else -> LazyVerticalGrid(
                    columns = GridCells.Fixed(2),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier.fillMaxWidth().weight(1f),
                ) {
                    ui.sections.forEach { section ->
                        item(key = "c-" + section.categoria, span = { GridItemSpan(maxLineSpan) }) {
                            SectionLabel(section.nombre, Modifier.padding(top = 8.dp), color = CategoriaColores.color(section.categoria, colors.oscuro))
                        }
                        items(section.tipos, key = { "t-" + it.idTipo }) { tipo -> TypeTile(section.categoria, tipo) { onPick(tipo) } }
                    }
                }
            }
        }
        Surface(
            onClick = onClose,
            shape = CircleShape,
            color = colors.panel,
            border = androidx.compose.foundation.BorderStroke(2.dp, scheme.outline),
            modifier = Modifier.align(Alignment.BottomCenter).navigationBarsPadding().padding(bottom = 20.dp).size(86.dp),
        ) {
            Box(contentAlignment = Alignment.Center) { Text("Cancelar", fontWeight = FontWeight.Bold, style = MaterialTheme.typography.labelLarge) }
        }
    }
}

@Composable
private fun TypeTile(categoria: String, tipo: TipoIncidente, onClick: () -> Unit) {
    val colors = LocalAlertaColors.current
    val tint = CategoriaColores.color(categoria, colors.oscuro)
    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(22.dp),
        color = tint.copy(alpha = if (colors.oscuro) 0.12f else 0.08f),
        border = androidx.compose.foundation.BorderStroke(1.dp, tint.copy(alpha = 0.6f)),
        modifier = Modifier.fillMaxWidth().heightIn(min = 104.dp),
    ) {
        Column(
            Modifier.padding(10.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(6.dp, Alignment.CenterVertically),
        ) {
            Icon(CategoriaColores.icono(categoria), contentDescription = null, tint = tint, modifier = Modifier.size(28.dp))
            Text(tipo.nombre, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center, style = MaterialTheme.typography.bodyMedium)
            if (tipo.muestraAvisoSeguridad || categoria == com.visordatossig.alerta.report.CATEGORIA_RIESGO) {
                Text("Con aviso de seguridad", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}
