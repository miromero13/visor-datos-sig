package com.visordatossig.alerta.ui.report

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.ReportePropio
import com.visordatossig.alerta.report.PendingReport
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.report.ReportRepository
import com.visordatossig.alerta.report.estadoCiudadano
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.ui.theme.RutaSegura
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
)

/** «Mis reportes» (PT-23): la cola del teléfono más `GET /api/incidentes/mios` con sus estados. */
@HiltViewModel
class MyReportsViewModel @Inject constructor(private val reports: ReportRepository) : ViewModel() {
    private val _ui = MutableStateFlow(MyReportsUi())
    val ui: StateFlow<MyReportsUi> = _ui.asStateFlow()
    val unsent: StateFlow<List<PendingReport>> = reports.unsent.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), emptyList())

    init {
        refresh()
    }

    fun refresh() {
        _ui.update { it.copy(loading = true, error = null) }
        viewModelScope.launch {
            when (val r = reports.mine()) {
                is ApiResult.Ok -> _ui.update { it.copy(loading = false, items = r.data) }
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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MyReportsScreen(onBack: () -> Unit, viewModel: MyReportsViewModel = hiltViewModel()) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val unsent by viewModel.unsent.collectAsStateWithLifecycle()
    BackHandler(onBack = onBack)
    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text("Mis reportes") },
            navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver al mapa") } },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = RutaSegura.Sign,
                titleContentColor = RutaSegura.OnSign,
                navigationIconContentColor = RutaSegura.OnSign,
            ),
        )
        PullToRefreshBox(isRefreshing = ui.loading, onRefresh = viewModel::refresh, modifier = Modifier.fillMaxSize()) {
            LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                item { Spacer8() }
                items(unsent, key = { "local-" + it.idempotencyKey }) { report ->
                    UnsentCard(report, retrying = ui.retrying, onRetry = viewModel::retryNow, onDiscard = { viewModel.discard(report) })
                }
                ui.error?.let { message -> item { Text(message, color = MaterialTheme.colorScheme.error) } }
                if (!ui.loading && ui.error == null && ui.items.isEmpty() && unsent.isEmpty()) {
                    item { Text("Todavía no enviaste reportes.", color = RutaSegura.Muted) }
                }
                items(ui.items, key = { it.id }) { ReportCard(it) }
                item { Spacer8() }
            }
        }
    }
}

@Composable
private fun Spacer8() = androidx.compose.foundation.layout.Spacer(Modifier.padding(4.dp))

@Composable
private fun UnsentCard(report: PendingReport, retrying: Boolean, onRetry: () -> Unit, onDiscard: () -> Unit) {
    val rejected = report.estado == QueueState.REJECTED
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = if (rejected) RutaSegura.BadSoft else RutaSegura.InfoSoft,
        border = BorderStroke(1.dp, RutaSegura.Line),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(report.tipoNombre, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            Text(if (rejected) "No se envió" else "Pendiente de envío", fontWeight = FontWeight.Bold)
            Text(
                if (rejected) report.ultimoError ?: "La API no aceptó el reporte."
                else "Guardado en este teléfono. Se envía solo cuando vuelve la señal.",
                style = MaterialTheme.typography.bodyMedium,
            )
            if (!rejected && report.ultimoError != null) Text(report.ultimoError, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
            Row {
                if (!rejected) TextButton(onClick = onRetry, enabled = !retrying) { Text(if (retrying) "Enviando…" else "Reintentar ahora") }
                TextButton(onClick = onDiscard) { Text("Descartar") }
            }
        }
    }
}

@Composable
private fun ReportCard(report: ReportePropio) {
    val estado = estadoCiudadano(report.estado, report.derivadoA)
    val uri = LocalUriHandler.current
    Surface(shape = RoundedCornerShape(12.dp), color = RutaSegura.Card, border = BorderStroke(1.dp, RutaSegura.Line), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(report.codigoSeguimiento, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                RouteFormat.dateTime(report.fechaReporte)?.let { Text(it, color = RutaSegura.Muted) }
            }
            report.tipo?.let { Text(it, style = MaterialTheme.typography.bodyLarge) }
            Text(estado.titulo, fontWeight = FontWeight.SemiBold, color = RutaSegura.Sign)
            if (estado.detalle.isNotBlank()) Text(estado.detalle, style = MaterialTheme.typography.bodyMedium)
            val canal = report.derivadoA?.canalOficialUrl?.takeIf { it.startsWith("https://") || it.startsWith("http://") }
            if (report.estado == "Derivado" && canal != null) {
                TextButton(onClick = { runCatching { uri.openUri(canal) } }) { Text(report.derivadoA?.canalOficialTexto ?: "Abrir el canal oficial") }
            } else if (report.estado == "Derivado") {
                report.derivadoA?.canalOficialTexto?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
            }
        }
    }
}
