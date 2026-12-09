package com.visordatossig.alerta.ui.validador

import android.graphics.BitmapFactory
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.network.EntidadResponsable
import com.visordatossig.alerta.network.IncidenteEquipo
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.validador.Bandeja
import com.visordatossig.alerta.ui.theme.RutaSegura
import java.util.Locale

/**
 * Modo Validador (PT-25): bandeja de pendientes cercanos (y de validados para derivar o resolver), detalle con foto
 * (solo el equipo la ve) y acciones rápidas. La edición completa de restricciones queda en el panel web.
 */
@Composable
fun ValidadorScreen(viewModel: ValidadorViewModel = hiltViewModel()) {
    val detail by viewModel.detail.collectAsStateWithLifecycle()
    val types by viewModel.types.collectAsStateWithLifecycle()
    val current = detail
    if (current != null) {
        BackHandler(onBack = viewModel::close)
        DetailScreen(current, types, viewModel)
    } else {
        InboxScreen(viewModel)
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun InboxScreen(viewModel: ValidadorViewModel) {
    val inbox by viewModel.inbox.collectAsStateWithLifecycle()
    Column(Modifier.fillMaxSize()) {
        TabRow(selectedTabIndex = inbox.bandeja.ordinal) {
            Bandeja.entries.forEach { b ->
                Tab(selected = b == inbox.bandeja, onClick = { viewModel.select(b) }, text = { Text(b.label) })
            }
        }
        PullToRefreshBox(isRefreshing = inbox.loading, onRefresh = viewModel::refresh, modifier = Modifier.fillMaxSize()) {
            LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                item { Spacer(Modifier.size(4.dp)) }
                inbox.sinRemapear?.takeIf { it > 0 }?.let { n ->
                    item {
                        Surface(color = RutaSegura.Warn, shape = RoundedCornerShape(10.dp)) {
                            Text(
                                "$n restricciones quedaron sin re-mapear después de recargar la red vial: el ruteo no las aplica. Revisalas en el panel web.",
                                color = RutaSegura.OnWarn,
                                modifier = Modifier.padding(10.dp),
                            )
                        }
                    }
                }
                inbox.error?.let { item { Text(it, color = MaterialTheme.colorScheme.error) } }
                if (!inbox.loading && inbox.error == null && inbox.items.isEmpty()) {
                    item {
                        Text(
                            if (inbox.bandeja == Bandeja.Pendientes) "No hay reportes pendientes. Deslizá hacia abajo para actualizar."
                            else "No hay incidentes validados vigentes.",
                            color = RutaSegura.Muted,
                        )
                    }
                }
                items(inbox.items, key = { it.id }) { InboxRow(it, onClick = { viewModel.open(it.id) }) }
                item { Spacer(Modifier.size(8.dp)) }
            }
        }
    }
}

@Composable
private fun InboxRow(item: IncidenteEquipo, onClick: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = RutaSegura.Card,
        border = BorderStroke(1.dp, RutaSegura.Line),
        modifier = Modifier.fillMaxWidth().heightIn(min = 64.dp).clickable(role = Role.Button, onClick = onClick),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(item.tipo ?: "Tipo ${item.idTipo}", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                if (item.tieneFoto) Text("Con foto", color = RutaSegura.Sign, style = MaterialTheme.typography.labelMedium)
            }
            Text(listOfNotNull(item.codigoSeguimiento, RouteFormat.dateTime(item.fechaReporte), item.estado).joinToString(" · "), color = RutaSegura.Muted)
            item.descripcion?.let { Text(it, maxLines = 2, style = MaterialTheme.typography.bodyMedium) }
        }
    }
}

@Composable
private fun DetailScreen(detail: DetailUi, types: List<TipoIncidente>, viewModel: ValidadorViewModel) {
    var dialog by remember { mutableStateOf<String?>(null) }
    Column(Modifier.fillMaxSize()) {
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(4.dp)) {
            IconButton(onClick = viewModel::close) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver a la bandeja") }
            Text("Revisión", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
        }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            when {
                detail.loading -> CircularProgressIndicator()
                detail.error != null -> Text(detail.error, color = MaterialTheme.colorScheme.error)
                detail.data != null -> {
                    val incidente = detail.data.incidente
                    Text(incidente.tipo ?: "Tipo ${incidente.idTipo}", style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold)
                    Text("${incidente.codigoSeguimiento} · ${incidente.estado}", color = RutaSegura.Muted)
                    RouteFormat.dateTime(incidente.fechaReporte)?.let { Text("Reportado: $it") }
                    Text(String.format(Locale.ROOT, "Ubicación: %.5f, %.5f", incidente.lat, incidente.lon))
                    incidente.restriccionRuteo?.takeIf { it != "Ninguna" }?.let {
                        Text(if (it == "Bloqueo") "Al validar, bloquea el tramo sugerido en el ruteo." else "Al validar, penaliza los tramos cercanos en el ruteo.")
                    }
                    if (detail.data.tramosSugeridos.isNotEmpty()) Text("Tramos sugeridos: ${detail.data.tramosSugeridos.joinToString()}", style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
                    incidente.descripcion?.let { Text("«$it»", style = MaterialTheme.typography.bodyLarge) }
                    incidente.vigenteHasta?.let { RouteFormat.dateTime(it)?.let { v -> Text("Vigente hasta $v") } }
                    incidente.derivadoA?.etiqueta?.let { Text(it, fontWeight = FontWeight.SemiBold) }
                    if (incidente.tieneFoto) {
                        when {
                            detail.photo != null -> {
                                val bitmap = remember(detail.photo) { BitmapFactory.decodeByteArray(detail.photo, 0, detail.photo.size)?.asImageBitmap() }
                                bitmap?.let { Image(it, contentDescription = "Foto del reporte", contentScale = ContentScale.FillWidth, modifier = Modifier.fillMaxWidth()) }
                            }
                            detail.photoError != null -> Text(detail.photoError, color = RutaSegura.Muted)
                            else -> Text("Cargando la foto…", color = RutaSegura.Muted)
                        }
                    }
                    detail.message?.let {
                        Surface(color = RutaSegura.InfoSoft, shape = RoundedCornerShape(10.dp)) { Text(it, modifier = Modifier.padding(10.dp)) }
                    }
                    Actions(detail, incidente, onDialog = { dialog = it }, viewModel = viewModel)
                }
            }
        }
    }
    val incidente = detail.data?.incidente
    when (dialog) {
        "validar" -> if (incidente != null) ValidateDialog(incidente, types, onDismiss = { dialog = null }) { tipo, hours, until ->
            viewModel.validate(incidente, tipo, hours, until).also { if (it == null) dialog = null }
        }
        "rechazar" -> if (incidente != null) RejectDialog(onDismiss = { dialog = null }) { motivo -> viewModel.reject(incidente.id, motivo); dialog = null }
        "derivar" -> if (incidente != null) DeriveDialog(detail.entities, detail.entitiesError, onDismiss = { dialog = null }) { entidad ->
            viewModel.derive(incidente.id, entidad); dialog = null
        }
    }
}

@Composable
private fun Actions(detail: DetailUi, incidente: IncidenteEquipo, onDialog: (String) -> Unit, viewModel: ValidadorViewModel) {
    val enabled = !detail.working
    when (incidente.estado) {
        "Pendiente" -> {
            Button(onClick = { onDialog("validar") }, enabled = enabled, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Validar") }
            detail.data?.sugerenciaFusion?.let { s ->
                OutlinedButton(onClick = { viewModel.merge(incidente.id, s.id, s.codigoSeguimiento) }, enabled = enabled, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) {
                    Text(String.format(Locale.ROOT, "Fusionar con %s (a %.0f m)", s.codigoSeguimiento, s.distanciaM))
                }
            }
            OutlinedButton(
                onClick = { onDialog("rechazar") },
                enabled = enabled,
                modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = RutaSegura.Bad),
            ) { Text("Rechazar") }
        }
        "Validado" -> {
            Button(onClick = { viewModel.loadEntities(); onDialog("derivar") }, enabled = enabled, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Derivar") }
            OutlinedButton(onClick = { viewModel.resolve(incidente.id) }, enabled = enabled, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Marcar como resuelto") }
        }
        "Derivado" -> OutlinedButton(onClick = { viewModel.resolve(incidente.id) }, enabled = enabled, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Marcar como resuelto") }
        else -> Text("Este incidente ya está cerrado.", color = RutaSegura.Muted)
    }
    if (detail.working) CircularProgressIndicator(Modifier.size(24.dp))
}

/** Tipo (corregible) y vigencia: por defecto la del tipo (D31), ajustable; «hasta resolver» solo si el tipo lo admite. */
@Composable
private fun ValidateDialog(incidente: IncidenteEquipo, types: List<TipoIncidente>, onDismiss: () -> Unit, onConfirm: (TipoIncidente, Double?, Boolean) -> String?) {
    val initial = types.firstOrNull { it.idTipo == incidente.idTipo }
        ?: TipoIncidente(incidente.idTipo, nombre = incidente.tipo ?: "Tipo ${incidente.idTipo}", restriccionRuteo = incidente.restriccionRuteo)
    var tipo by remember { mutableStateOf(initial) }
    var hoursText by remember { mutableStateOf(initial.vigenciaPorDefectoHoras?.toString().orEmpty()) }
    var untilResolved by remember { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Validar") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text("Tipo", fontWeight = FontWeight.SemiBold)
                OutlinedButton(onClick = { menu = true }, enabled = types.isNotEmpty(), modifier = Modifier.fillMaxWidth()) { Text(tipo.nombre) }
                DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                    types.forEach { t ->
                        DropdownMenuItem(text = { Text(t.nombre) }, onClick = {
                            tipo = t
                            hoursText = t.vigenciaPorDefectoHoras?.toString().orEmpty()
                            if (!t.vigenciaHastaResolver) untilResolved = false
                            menu = false
                        })
                    }
                }
                if (tipo.vigenciaHastaResolver) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text("Hasta resolver", modifier = Modifier.weight(1f))
                        Switch(checked = untilResolved, onCheckedChange = { untilResolved = it })
                    }
                }
                if (!untilResolved) {
                    OutlinedTextField(
                        value = hoursText,
                        onValueChange = { hoursText = it.filter { c -> c.isDigit() || c == '.' || c == ',' }; error = null },
                        label = { Text("Vigencia (horas)") },
                        supportingText = { tipo.vigenciaPorDefectoHoras?.let { Text("Propuesta del tipo: $it h") } },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        singleLine = true,
                    )
                }
                error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                val hours = hoursText.replace(',', '.').trim().takeIf { it.isNotEmpty() }?.toDoubleOrNull()
                if (!untilResolved && hoursText.isNotBlank() && hours == null) error = "Escribí la vigencia en horas."
                else error = onConfirm(tipo, hours, untilResolved)
            }) { Text("Validar") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancelar") } },
    )
}

@Composable
private fun RejectDialog(onDismiss: () -> Unit, onConfirm: (String?) -> Unit) {
    var motivo by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Rechazar") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("No se publica. El motivo queda en el registro de auditoría.")
                OutlinedTextField(value = motivo, onValueChange = { motivo = it.take(300) }, label = { Text("Motivo (opcional)") })
            }
        },
        confirmButton = { TextButton(onClick = { onConfirm(motivo) }) { Text("Rechazar") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancelar") } },
    )
}

@Composable
private fun DeriveDialog(entities: List<EntidadResponsable>?, error: String?, onDismiss: () -> Unit, onChoose: (EntidadResponsable) -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Derivar a una entidad") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                when {
                    entities == null -> CircularProgressIndicator()
                    error != null -> Text(error)
                    else -> entities.forEach { e ->
                        TextButton(onClick = { onChoose(e) }, modifier = Modifier.fillMaxWidth()) {
                            Text(if (e.verificado) e.nombre else "${e.nombre} (canal a verificar)")
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Cerrar") } },
    )
}
