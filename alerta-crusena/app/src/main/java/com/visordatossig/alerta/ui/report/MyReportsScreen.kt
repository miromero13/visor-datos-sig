package com.visordatossig.alerta.ui.report

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Immutable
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.ReportePropio
import com.visordatossig.alerta.report.PendingReport
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.report.ReportRepository
import com.visordatossig.alerta.ui.components.AlertaBanner
import com.visordatossig.alerta.ui.components.AlertaShapes
import com.visordatossig.alerta.ui.components.AlertaTopBar
import com.visordatossig.alerta.ui.components.BannerKind
import com.visordatossig.alerta.ui.components.MonoStyle
import com.visordatossig.alerta.ui.components.SectionLabel
import com.visordatossig.alerta.ui.components.StatusPill
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class MyReportsUi(
    val loading: Boolean = true,
    val items: List<ReportePropio> = emptyList(),
    val error: String? = null,
    val retrying: Boolean = false,
    /** Reporte del aviso «Cambio de estado de tu reporte» tocado (T29): se resalta y la lista se mueve hasta él. */
    val highlightId: String? = null,
    /** Aviso de un solo uso (el reporte del aviso no está en la lista). */
    val notice: String? = null,
) {
    /** Posición del reporte resaltado entre [items], o null si no está (o no hay ninguno). */
    val highlightIndex: Int? get() = highlightId?.let { id -> items.indexOfFirst { it.id == id }.takeIf { it >= 0 } }
}

object MyReportsMessages {
    const val NOT_FOUND = "No encontramos ese reporte en tu lista. Deslizá hacia abajo para actualizar."
}

/**
 * «Mis reportes» (PT-23): la cola del teléfono más `GET /api/incidentes/mios` con sus estados. Un aviso de cambio de
 * estado tocado (T29) vuelve a leer la lista y resalta su reporte ([focus]).
 */
@HiltViewModel
class MyReportsViewModel @Inject constructor(private val reports: ReportRepository) : ViewModel() {
    private val _ui = MutableStateFlow(MyReportsUi())
    val ui: StateFlow<MyReportsUi> = _ui.asStateFlow()
    val unsent: StateFlow<List<PendingReport>> = reports.unsent.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), emptyList())

    init {
        refresh()
    }

    /** Abre la lista en el reporte [id] (el estado cambió en el servidor: se vuelve a leer). */
    fun focus(id: String) {
        _ui.update { it.copy(highlightId = id, notice = null) }
        refresh()
    }

    fun dismissNotice() = _ui.update { it.copy(notice = null) }

    fun refresh() {
        _ui.update { it.copy(loading = true, error = null) }
        viewModelScope.launch {
            when (val r = reports.mine()) {
                is ApiResult.Ok -> _ui.update { current ->
                    val missing = current.highlightId != null && r.data.none { it.id == current.highlightId }
                    current.copy(loading = false, items = r.data, notice = if (missing) MyReportsMessages.NOT_FOUND else null)
                }
                is ApiResult.Problem -> _ui.update { it.copy(loading = false, error = r.message) }
                is ApiResult.Network -> _ui.update { it.copy(loading = false, error = r.message) }
            }
        }
    }

    fun retryNow() {
        _ui.update { it.copy(retrying = true) }
        viewModelScope.launch {
            reports.retryNow()
            _ui.update { it.copy(retrying = false) }
            refresh()
        }
    }

    fun discard(report: PendingReport) {
        viewModelScope.launch { reports.discard(report) }
    }
}

/**
 * «Mis reportes» con el diseño 03 «Seguimiento» del 01 (S22): código de seguimiento grande, píldora de estado y riel
 * con los estados reales de la API. La consulta por código de otra persona no existe en la API, así que no se ofrece.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MyReportsScreen(
    onBack: () -> Unit,
    focusId: String? = null,
    onFocusHandled: () -> Unit = {},
    viewModel: MyReportsViewModel = hiltViewModel(),
) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val unsent by viewModel.unsent.collectAsStateWithLifecycle()
    val focusHandled by rememberUpdatedState(onFocusHandled)
    BackHandler(onBack = onBack)
    LaunchedEffect(focusId) {
        if (focusId != null) {
            viewModel.focus(focusId)
            focusHandled()
        }
    }
    val listState = rememberLazyListState()
    // Encabezado (1) + reportes sin enviar + aviso + error van antes de la lista del servidor.
    val before = 1 + unsent.size + (if (ui.notice != null) 1 else 0) + (if (ui.error != null) 1 else 0)
    LaunchedEffect(ui.highlightIndex, ui.loading) {
        val index = ui.highlightIndex ?: return@LaunchedEffect
        if (!ui.loading) listState.animateScrollToItem(before + index)
    }
    Column(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        AlertaTopBar("Mis reportes", onBack = onBack, backLabel = "Volver al radar")
        PullToRefreshBox(isRefreshing = ui.loading, onRefresh = viewModel::refresh, modifier = Modifier.fillMaxSize()) {
            LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp), state = listState, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                item { Spacer(Modifier.height(4.dp)) }
                items(unsent, key = { "local-" + it.idempotencyKey }) { report ->
                    UnsentCard(report, retrying = ui.retrying, onRetry = viewModel::retryNow, onDiscard = { viewModel.discard(report) })
                }
                ui.notice?.let { message ->
                    item {
                        AlertaBanner(BannerKind.Info, icon = Icons.Filled.Info, body = message, action = {
                            TextButton(onClick = viewModel::dismissNotice) { Text("Entendido") }
                        })
                    }
                }
                ui.error?.let { message ->
                    item {
                        AlertaBanner(
                            BannerKind.Error,
                            Modifier.semantics { liveRegion = LiveRegionMode.Polite },
                            icon = Icons.Filled.ErrorOutline,
                            title = "No se pudo actualizar la lista.",
                            body = message,
                            action = { TextButton(onClick = viewModel::refresh) { Text("Reintentar") } },
                        )
                    }
                }
                if (!ui.loading && ui.error == null && ui.items.isEmpty() && unsent.isEmpty()) {
                    item { EmptyReports() }
                }
                itemsIndexed(ui.items, key = { _, it -> it.id }) { index, report ->
                    ReportCard(report, highlighted = report.id == ui.highlightId, startExpanded = index == 0 || report.id == ui.highlightId)
                }
                item { Spacer(Modifier.height(16.dp)) }
            }
        }
    }
}

@Composable
private fun EmptyReports() {
    val colors = LocalAlertaColors.current
    Surface(shape = AlertaShapes.Panel, color = colors.panel, border = BorderStroke(1.dp, colors.panelBorde), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Text("Todavía no enviaste reportes.", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
            Text(
                "Cuando reportes algo, acá vas a ver su código de seguimiento y en qué estado está.",
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun UnsentCard(report: PendingReport, retrying: Boolean, onRetry: () -> Unit, onDiscard: () -> Unit) {
    val rejected = report.estado == QueueState.REJECTED
    AlertaBanner(
        if (rejected) BannerKind.Error else BannerKind.Aviso,
        icon = if (rejected) Icons.Filled.ErrorOutline else Icons.Filled.CloudOff,
        title = report.tipoNombre + " · " + (if (rejected) "No se envió" else "Pendiente de envío"),
        body = buildString {
            append(
                if (rejected) report.ultimoError ?: "La API no aceptó el reporte."
                else "Guardado en este teléfono. Se envía solo cuando vuelve la señal; el código aparece al enviarse."
            )
            if (!rejected && report.ultimoError != null) append("\n").append(report.ultimoError)
        },
    )
    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        if (!rejected) TextButton(onClick = onRetry, enabled = !retrying) { Text(if (retrying) "Enviando…" else "Reintentar ahora") }
        TextButton(onClick = onDiscard) { Text("Descartar") }
    }
}

/** Colores de la píldora para cada [TonoEstado], del tema actual. */
@Immutable
data class TonoColores(val fondo: Color, val texto: Color, val borde: Color)

@Composable
fun tonoColores(tono: TonoEstado): TonoColores {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    return when (tono) {
        TonoEstado.Aviso -> TonoColores(colors.aviso, colors.onAviso, colors.avisoBorde)
        TonoEstado.Acento -> TonoColores(colors.acentoSuave, scheme.primary, scheme.primary.copy(alpha = 0.6f))
        TonoEstado.Exito -> TonoColores(colors.exitoSuave, colors.exito, colors.exito.copy(alpha = 0.6f))
        TonoEstado.Peligro -> TonoColores(colors.peligroSuave, colors.onPeligroSuave, scheme.error)
        TonoEstado.Info -> TonoColores(scheme.surfaceContainerHigh, colors.info, colors.info.copy(alpha = 0.6f))
        TonoEstado.Neutro -> TonoColores(scheme.surfaceContainerHigh, scheme.onSurfaceVariant, scheme.outline)
    }
}

@Composable
private fun ReportCard(report: ReportePropio, highlighted: Boolean, startExpanded: Boolean) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val uri = LocalUriHandler.current
    val clipboard = LocalClipboardManager.current
    val seguimiento = remember(report) { Seguimiento.of(report) }
    val tono = tonoColores(seguimiento.tono)
    var expanded by rememberSaveable(report.id) { mutableStateOf(startExpanded) }
    var copied by remember { mutableStateOf(false) }
    Surface(
        shape = AlertaShapes.Panel,
        color = if (highlighted) colors.acentoSuave else colors.panel,
        border = if (highlighted) BorderStroke(2.dp, scheme.primary) else BorderStroke(1.dp, colors.panelBorde),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            SectionLabel("Código de seguimiento")
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    report.codigoSeguimiento,
                    style = MonoStyle.merge(MaterialTheme.typography.headlineMedium),
                    fontWeight = FontWeight.Bold,
                    letterSpacing = 2.sp,
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = {
                    clipboard.setText(AnnotatedString(report.codigoSeguimiento))
                    copied = true
                }) { Icon(Icons.Filled.ContentCopy, contentDescription = "Copiar el código ${report.codigoSeguimiento}") }
            }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                StatusPill(seguimiento.pill, tono.fondo, tono.texto, tono.borde)
                report.tipo?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = scheme.onSurfaceVariant, modifier = Modifier.weight(1f)) }
            }
            if (seguimiento.detalle.isNotBlank()) Text(seguimiento.detalle, style = MaterialTheme.typography.bodyMedium)
            if (copied) Text("Código copiado.", color = scheme.primary, style = MaterialTheme.typography.bodySmall, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
            val canal = report.derivadoA?.canalOficialUrl?.takeIf { it.startsWith("https://") || it.startsWith("http://") }
            if (report.estado == "Derivado" && canal != null) {
                TextButton(onClick = { runCatching { uri.openUri(canal) } }) { Text(report.derivadoA?.canalOficialTexto ?: "Abrir el canal oficial") }
            } else if (report.estado == "Derivado") {
                report.derivadoA?.canalOficialTexto?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
            }
            Row(
                Modifier
                    .fillMaxWidth()
                    .heightIn(min = 44.dp)
                    .clip(AlertaShapes.Control)
                    .clickable(role = Role.Button, onClickLabel = if (expanded) "Ocultar el progreso" else "Ver el progreso") { expanded = !expanded }
                    .semantics { stateDescription = if (expanded) "Progreso visible" else "Progreso oculto" },
                verticalAlignment = Alignment.CenterVertically,
            ) {
                SectionLabel("Progreso del reporte", Modifier.weight(1f))
                Icon(if (expanded) Icons.Filled.ExpandLess else Icons.Filled.ExpandMore, contentDescription = null, tint = scheme.onSurfaceVariant)
            }
            if (expanded) Rail(seguimiento.pasos)
        }
    }
}

/** Riel de estados (`.rail` del 01). */
@Composable
private fun Rail(pasos: List<PasoSeguimiento>) {
    val scheme = MaterialTheme.colorScheme
    val colors = LocalAlertaColors.current
    Column(Modifier.semantics { contentDescription = "Progreso del reporte" }) {
        pasos.forEachIndexed { index, paso ->
            Row(Modifier.fillMaxWidth()) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    val (fondo, borde, texto) = when (paso.estado) {
                        PasoEstado.Actual -> Triple(scheme.primary, scheme.primary, scheme.onPrimary)
                        PasoEstado.Hecho -> Triple(scheme.background, scheme.primary, scheme.primary)
                        PasoEstado.Pendiente -> Triple(scheme.background, scheme.outline, scheme.onSurfaceVariant)
                    }
                    Box(
                        Modifier.size(28.dp).clip(CircleShape).background(fondo).border(2.dp, borde, CircleShape),
                        contentAlignment = Alignment.Center,
                    ) {
                        if (paso.estado == PasoEstado.Hecho) Icon(Icons.Filled.Check, contentDescription = null, tint = texto, modifier = Modifier.size(16.dp))
                        else Text("${index + 1}", color = texto, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
                    }
                    if (index < pasos.lastIndex) Box(Modifier.width(2.dp).height(26.dp).background(colors.panelBorde))
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f).padding(top = 3.dp).semantics(mergeDescendants = true) {
                    stateDescription = when (paso.estado) {
                        PasoEstado.Hecho -> "hecho"
                        PasoEstado.Actual -> "estado actual"
                        PasoEstado.Pendiente -> "pendiente"
                    }
                }) {
                    Text(
                        paso.titulo,
                        fontWeight = if (paso.estado == PasoEstado.Actual) FontWeight.Bold else FontWeight.SemiBold,
                        color = if (paso.estado == PasoEstado.Pendiente) scheme.onSurfaceVariant else scheme.onSurface,
                    )
                    paso.detalle?.let {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            if (index == 0) {
                                Icon(Icons.Filled.Schedule, contentDescription = null, tint = scheme.onSurfaceVariant, modifier = Modifier.size(14.dp))
                                Spacer(Modifier.width(4.dp))
                            }
                            Text(it, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }
    }
}
