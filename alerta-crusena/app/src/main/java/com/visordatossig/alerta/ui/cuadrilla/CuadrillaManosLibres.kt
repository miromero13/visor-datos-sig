package com.visordatossig.alerta.ui.cuadrilla

import android.Manifest
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.border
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.Inbox
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.ReportProblem
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.map.MapOverlays
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.report.CameraCapture
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import java.util.Locale

// =================================================================================================================
// 03 · Manos libres — una orden por vez, objetivos ≥ 56 dp, radio 28, estado de un vistazo y vibración.
// =================================================================================================================

/** Vibra al aparecer un aviso: confirmación o rechazo (orden quitada, error de carga). */
@Composable
private fun VibrarConAvisos(ui: CuadrillaUi) {
    val hapticos = rememberHapticos()
    LaunchedEffect(ui.message, ui.ordenQuitada) {
        if (ui.message != null) if (ui.ordenQuitada) hapticos.rechazo() else hapticos.confirmar()
    }
    LaunchedEffect(ui.error) { if (ui.error != null) hapticos.rechazo() }
}

@Composable
internal fun ManosLibresOrdenes(ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val hapticos = rememberHapticos()
    VibrarConAvisos(ui)
    val vistazo = Vistazo.de(ui)
    val orden = ui.orders.getOrNull(ui.focusedIndex.coerceIn(0, (ui.orders.size - 1).coerceAtLeast(0)))

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 10.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        SelectorModo(ui.modo, { hapticos.toque(); viewModel.setModo(it) }, grande = true)
        // Turno con GPS (S29, D1): «Iniciar turno» / «Terminar turno» con botones grandes.
        TarjetaTurno(grande = true)

        vistazo?.let { EstadoDeUnVistazo(it, ui, viewModel) }
        if (ui.message != null && !ui.ordenQuitada) AvisoMensaje(ui, grande = true, onCerrar = viewModel::dismissMessage)

        if (orden != null) {
            SiguienteOrden(
                orden = orden,
                indice = ui.focusedIndex + 1,
                total = ui.orders.size,
                onIr = { hapticos.toque(); viewModel.openOrder(orden) },
            )
        }

        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            if (ui.orders.size > 1) {
                BotonGrande(
                    texto = "Siguiente (${ui.focusedIndex + 1}/${ui.orders.size})",
                    modifier = Modifier.weight(1f),
                    contorno = true,
                ) { hapticos.toque(); viewModel.nextFocusedOrder() }
            }
            BotonGrande(
                texto = if (ui.unsent.isEmpty()) "Envíos" else "Envíos (${ui.unsent.size})",
                icono = Icons.Filled.CloudQueue,
                modifier = Modifier.weight(1f),
                contorno = true,
            ) { hapticos.toque(); viewModel.openQueue() }
        }
        BotonGrande(
            texto = if (ui.loading) "Actualizando…" else "Actualizar órdenes",
            icono = Icons.Filled.Refresh,
            habilitado = !ui.loading,
            contorno = true,
        ) { hapticos.toque(); viewModel.refreshOrders() }
        Spacer(Modifier.height(8.dp))
    }
}

/** Botón ancho del 03 (`.big-btn`): 72 dp, radio 28, texto 20–22 sp. */
@Composable
private fun BotonGrande(
    texto: String,
    modifier: Modifier = Modifier,
    icono: ImageVector? = null,
    contorno: Boolean = false,
    habilitado: Boolean = true,
    onClick: () -> Unit,
) {
    val cs = MaterialTheme.colorScheme
    if (contorno) {
        OutlinedButton(
            onClick = onClick,
            enabled = habilitado,
            shape = Medidas.Grande,
            border = BorderStroke(3.dp, if (habilitado) cs.onSurface else cs.outlineVariant),
            modifier = modifier.fillMaxWidth().heightIn(min = Medidas.BotonGrande),
        ) {
            icono?.let { Icon(it, contentDescription = null, tint = cs.onSurface, modifier = Modifier.size(28.dp)) }
            Text(if (icono != null) "  $texto" else texto, color = cs.onSurface, fontSize = 19.sp, fontWeight = FontWeight.Black)
        }
    } else {
        Button(
            onClick = onClick,
            enabled = habilitado,
            shape = Medidas.Grande,
            modifier = modifier.fillMaxWidth().heightIn(min = Medidas.BotonGrande),
        ) {
            icono?.let { Icon(it, contentDescription = null, modifier = Modifier.size(28.dp)) }
            Text(if (icono != null) "  $texto" else texto, fontSize = 21.sp, fontWeight = FontWeight.Black)
        }
    }
}

/** Siguiente orden (03, pantalla 1): título de 34 sp, prioridad y «IR» del ancho del pulgar. */
@Composable
private fun SiguienteOrden(orden: OrdenCuadrilla, indice: Int, total: Int, onIr: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Surface(
        color = cs.surface,
        shape = Medidas.Grande,
        border = BorderStroke(3.dp, if (c.oscuro) c.panelBorde else cs.outline),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(
                listOfNotNull("SIGUIENTE · $indice DE $total", orden.codigo()).joinToString(" · "),
                color = cs.onSurfaceVariant,
                fontFamily = FontFamily.Monospace,
                fontWeight = FontWeight.Bold,
                fontSize = 14.sp,
                letterSpacing = 1.sp,
            )
            Text(
                orden.titulo(),
                fontSize = 34.sp,
                lineHeight = 37.sp,
                fontWeight = FontWeight.Black,
                modifier = Modifier.semantics { heading() },
            )
            orden.lugar()?.let { Text(it, color = cs.onSurfaceVariant, fontSize = 19.sp, lineHeight = 25.sp) }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                PrioridadChip(orden.prioridad, grande = true)
                if (orden.estado.equals("Observada", ignoreCase = true)) {
                    Surface(color = c.aviso, contentColor = c.onAviso, shape = Medidas.Pildora) {
                        Text("OBSERVADA", fontWeight = FontWeight.Black, fontSize = 16.sp, modifier = Modifier.padding(horizontal = 14.dp, vertical = 6.dp))
                    }
                }
            }
            Button(
                onClick = onIr,
                shape = Medidas.Grande,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = Medidas.BotonEnorme)
                    .semantics { contentDescription = "Ir a la orden ${orden.titulo()}: abre la ruta segura" },
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("IR", fontSize = 44.sp, fontWeight = FontWeight.Black, letterSpacing = 1.sp)
                    Text("Abrir la orden y la ruta segura", fontSize = 15.sp, fontWeight = FontWeight.Bold)
                }
            }
        }
    }
}

/** Estado de un vistazo (03, pantalla 5): media pantalla con ícono, título enorme y una sola acción. */
@Composable
private fun EstadoDeUnVistazo(vistazo: Vistazo, ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val pendientes = ui.unsent.count { it.estado == QueueState.PENDING }
    data class Vista(
        val icono: ImageVector?,
        val titulo: String,
        val texto: String,
        val borde: androidx.compose.ui.graphics.Color,
        val fondo: androidx.compose.ui.graphics.Color,
        val acento: androidx.compose.ui.graphics.Color,
        val accion: String?,
        val onAccion: (() -> Unit)?,
    )
    val v = when (vistazo) {
        Vistazo.Reasignada -> Vista(
            Icons.Filled.ReportProblem, "Orden reasignada o cerrada",
            "${ui.message.orEmpty()} Ya no está en tu lista.".trim(),
            c.avisoBorde, c.aviso, c.onAviso, "ENTENDIDO", viewModel::dismissMessage,
        )
        Vistazo.Cargando -> Vista(null, "Cargando órdenes…", "Buscando las órdenes de tu cuadrilla.", c.info, cs.surface, cs.onSurface, null, null)
        Vistazo.Error -> Vista(
            Icons.Filled.ErrorOutline, "No pudimos cargar tus órdenes", ui.error.orEmpty(),
            cs.error, cs.surface, cs.error, "VOLVER A INTENTAR", viewModel::refreshOrders,
        )
        Vistazo.EnvioConError -> Vista(
            Icons.Filled.ErrorOutline, "Envío rechazado",
            "El servidor rechazó una ejecución. Revisala en la pila de envíos.",
            cs.error, cs.surface, cs.error, "VER ENVÍOS", viewModel::openQueue,
        )
        Vistazo.EnvioPendiente -> Vista(
            Icons.Filled.CloudOff, "Envío pendiente",
            if (pendientes == 1) "1 ejecución guardada en el teléfono. Se envía sola al volver la señal."
            else "$pendientes ejecuciones guardadas en el teléfono. Se envían solas al volver la señal.",
            cs.outline, cs.surfaceContainerHigh, cs.onSurface, "VER ENVÍOS", viewModel::openQueue,
        )
        Vistazo.SinOrdenes -> Vista(
            Icons.Filled.Inbox, "Sin órdenes", "Cuando te asignen una orden va a aparecer acá.",
            cs.outline, cs.surface, cs.onSurface, "ACTUALIZAR", viewModel::refreshOrders,
        )
    }
    Surface(
        color = v.fondo,
        contentColor = if (v.fondo == c.aviso) c.onAviso else cs.onSurface,
        shape = Medidas.Grande,
        border = BorderStroke(4.dp, v.borde),
        modifier = Modifier.fillMaxWidth().heightIn(min = 220.dp).semantics {
            liveRegion = if (vistazo == Vistazo.Error || vistazo == Vistazo.Reasignada) LiveRegionMode.Assertive else LiveRegionMode.Polite
        },
    ) {
        Column(Modifier.padding(horizontal = 20.dp, vertical = 22.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (v.icono == null) CircularProgressIndicator(Modifier.size(64.dp), color = c.info, strokeWidth = 8.dp)
            else Icon(v.icono, contentDescription = null, tint = v.acento, modifier = Modifier.size(72.dp))
            Text(v.titulo, fontSize = 34.sp, lineHeight = 37.sp, fontWeight = FontWeight.Black, color = v.acento, modifier = Modifier.semantics { heading() })
            if (v.texto.isNotBlank()) Text(v.texto, fontSize = 18.sp, lineHeight = 24.sp)
            if (v.accion != null && v.onAccion != null) {
                OutlinedButton(
                    onClick = v.onAccion,
                    shape = Medidas.Grande,
                    border = BorderStroke(3.dp, v.acento),
                    modifier = Modifier.fillMaxWidth().heightIn(min = Medidas.BotonGrande),
                ) { Text(v.accion, color = v.acento, fontSize = 20.sp, fontWeight = FontWeight.Black) }
            }
        }
    }
}

// =================================================================================================================
// Orden: ruta segura enorme y franja de mapa (03, pantalla 2, sin voz)
// =================================================================================================================

@Composable
internal fun ManosLibresOrden(mapStyleUrl: String, detail: OrderDetailUi, viewModel: CuadrillaViewModel) {
    val context = LocalContext.current
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val hapticos = rememberHapticos()
    val orden = detail.order
    val inc = orden.incidente
    val permisoUbicacion = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.recomputeRoute()
    }
    val ruta = (detail.route as? RouteOutcome.Found)?.geometry.orEmpty()
    val foco = remember(orden.id, ruta.size) {
        when {
            ruta.size >= 2 -> MapFocus.Bounds(ruta)
            inc != null -> MapFocus.Point(LatLon(inc.lat, inc.lon), 16.0)
            else -> null
        }
    }
    val puntos = remember(orden.id, inc) { ordenesEnMapa(listOf(orden)) }
    LaunchedEffect(detail.route) { if (detail.route is RouteOutcome.Found) hapticos.confirmar() }

    Column(Modifier.fillMaxSize()) {
        CuadrillaBarra(orden.titulo(), "Volver a mis órdenes", viewModel::backToOrders, grande = true)
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                PrioridadChip(orden.prioridad, grande = true)
                orden.codigo()?.let { Text(it, color = cs.onSurfaceVariant, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold, fontSize = 15.sp) }
            }
            detail.detailError?.let { Aviso(TipoAviso.Error, "No pudimos actualizar la orden", it, grande = true) }
            TarjetaRuta(detail, grande = true) {
                if (context.hasLocationPermission()) viewModel.recomputeRoute() else permisoUbicacion.launch(LOCATION_PERMISSIONS)
            }
            if (inc != null) {
                Box(
                    Modifier
                        .fillMaxWidth()
                        .height(300.dp)
                        .border(3.dp, if (c.oscuro) c.panelBorde else cs.outlineVariant, Medidas.Grande)
                        .padding(3.dp),
                ) {
                    AlertaMap(
                        styleUrl = mapStyleUrl,
                        modifier = Modifier.fillMaxSize().semantics { contentDescription = "Mapa con la orden y la ruta segura" },
                        initialCamera = MapCamera(LatLon(inc.lat, inc.lon), 16.0),
                        overlays = MapOverlays(incidents = puntos, route = ruta),
                        focus = foco,
                    )
                }
            }
            if (orden.abierta) {
                Button(
                    onClick = { hapticos.toque(); viewModel.startExecution() },
                    shape = Medidas.Grande,
                    modifier = Modifier.fillMaxWidth().heightIn(min = 96.dp),
                ) { Text("LLEGUÉ · EJECUTAR", fontSize = 28.sp, fontWeight = FontWeight.Black) }
            } else {
                Aviso(TipoAviso.Info, "Orden ${orden.estado.lowercase(Locale.ROOT)}", "Esta orden ya no admite ejecuciones.", grande = true)
            }
            DatosOrden(orden, grande = true)
            Spacer(Modifier.height(12.dp))
        }
    }
}

// =================================================================================================================
// Ejecución: cámara grande y resultado con placas de 148 dp (03, pantallas 3 y 4)
// =================================================================================================================

@Composable
internal fun ManosLibresEjecucion(form: ExecutionFormUi, viewModel: CuadrillaViewModel) {
    val context = LocalContext.current
    val cs = MaterialTheme.colorScheme
    val hapticos = rememberHapticos()
    var camaraAbierta by rememberSaveable { mutableStateOf(false) }
    val permisoCamara = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        camaraAbierta = ok
        if (!ok) hapticos.rechazo()
    }
    val permisoUbicacion = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.captureGps()
    }
    LaunchedEffect(form.photoPath) { if (form.photoPath != null) hapticos.confirmar() }
    LaunchedEffect(form.photoError, form.error) { if (form.photoError != null || form.error != null) hapticos.rechazo() }

    if (camaraAbierta) {
        BackHandler { camaraAbierta = false }
        CameraCapture(onCaptured = { file -> camaraAbierta = false; viewModel.onPhotoCaptured(file) }, onCancel = { camaraAbierta = false })
        return
    }

    val faltantes = ReglasEjecucion.faltantes(form)
    Column(Modifier.fillMaxSize()) {
        CuadrillaBarra("Cerrar la orden", "Volver a la orden", viewModel::backToDetail, grande = true)
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Text(form.order.resumen(), color = cs.onSurfaceVariant, fontWeight = FontWeight.Bold, fontSize = 18.sp)

            // Cámara: obturador grande (la foto es opcional, igual que hoy).
            if (form.photoPath != null) {
                FotoEvidencia(form.photoPath, alto = 220.dp)
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedButton(
                        onClick = { permisoCamara.launch(Manifest.permission.CAMERA) },
                        enabled = !form.processingPhoto,
                        shape = Medidas.Grande,
                        border = BorderStroke(3.dp, cs.onSurface),
                        modifier = Modifier.weight(1f).heightIn(min = Medidas.BotonGrande),
                    ) { Text("Sacar otra", color = cs.onSurface, fontSize = 18.sp, fontWeight = FontWeight.Black) }
                    OutlinedButton(
                        onClick = viewModel::removePhoto,
                        shape = Medidas.Grande,
                        border = BorderStroke(3.dp, cs.error),
                        modifier = Modifier.weight(1f).heightIn(min = Medidas.BotonGrande),
                    ) { Text("Quitar", color = cs.error, fontSize = 18.sp, fontWeight = FontWeight.Black) }
                }
            } else {
                Button(
                    onClick = { hapticos.toque(); permisoCamara.launch(Manifest.permission.CAMERA) },
                    enabled = !form.processingPhoto,
                    shape = Medidas.Grande,
                    colors = ButtonDefaults.buttonColors(containerColor = cs.surfaceContainerHigh, contentColor = cs.onSurface),
                    modifier = Modifier.fillMaxWidth().heightIn(min = Medidas.BotonEnorme),
                ) {
                    if (form.processingPhoto) CircularProgressIndicator(Modifier.size(40.dp), color = cs.primary, strokeWidth = 5.dp)
                    else Icon(Icons.Filled.PhotoCamera, contentDescription = null, modifier = Modifier.size(48.dp))
                    Text(
                        if (form.processingPhoto) "  PREPARANDO…" else "  SACAR FOTO",
                        fontSize = 26.sp,
                        fontWeight = FontWeight.Black,
                    )
                }
            }
            form.photoError?.let { Text(it, color = cs.error, fontWeight = FontWeight.Black, fontSize = 17.sp) }

            Text("¿Cómo quedó?", fontSize = 32.sp, fontWeight = FontWeight.Black, modifier = Modifier.semantics { heading() })
            Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                ExecutionResult.entries.forEach { r ->
                    PlacaResultado(r, form.resultado == r) { hapticos.toque(); viewModel.selectResult(r) }
                }
            }

            CampoObservacion(form, viewModel::setObservation, grande = true)
            FilaGps(form, grande = true) {
                if (context.hasLocationPermission()) viewModel.captureGps() else permisoUbicacion.launch(LOCATION_PERMISSIONS)
            }

            ReglasEjecucion.textoFaltantes(faltantes)?.let {
                Text(it, color = cs.error, fontWeight = FontWeight.Black, fontSize = 18.sp, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
            }
            form.error?.let { Aviso(TipoAviso.Error, "No se pudo cerrar", it, grande = true) }

            Button(
                onClick = { hapticos.toque(); viewModel.submitExecution() },
                enabled = faltantes.isEmpty() && !form.submitting,
                shape = Medidas.Grande,
                modifier = Modifier.fillMaxWidth().heightIn(min = 96.dp),
            ) {
                if (form.submitting) {
                    CircularProgressIndicator(Modifier.size(32.dp), color = cs.onPrimary, strokeWidth = 4.dp)
                    Text("  ENVIANDO…", fontSize = 26.sp, fontWeight = FontWeight.Black)
                } else {
                    Icon(Icons.Filled.CheckCircle, contentDescription = null, modifier = Modifier.size(36.dp))
                    Text("  CERRAR Y ENVIAR", fontSize = 26.sp, fontWeight = FontWeight.Black)
                }
            }
            Text(
                "Sin señal, queda guardado en el teléfono y se envía una sola vez al volver la señal.",
                color = cs.onSurfaceVariant,
                fontSize = 16.sp,
            )
            Spacer(Modifier.height(12.dp))
        }
    }
}

/** Placa de resultado (`.tile` del 03): 148 dp, ícono de 56 dp, se distingue por ícono, texto y relleno. */
@Composable
private fun PlacaResultado(r: ExecutionResult, activa: Boolean, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val estilo = estiloResultado(r)
    val fondo = if (activa) estilo.color else cs.background
    val texto = if (activa) estilo.onColor else estilo.color
    Surface(
        color = fondo,
        contentColor = texto,
        shape = Medidas.Grande,
        border = BorderStroke(4.dp, estilo.color),
        modifier = Modifier
            .fillMaxWidth()
            .heightIn(min = 148.dp)
            .then(if (activa) Modifier.border(4.dp, c.foco, Medidas.Grande) else Modifier)
            .selectable(selected = activa, role = Role.RadioButton, onClick = onClick),
    ) {
        Row(
            Modifier.padding(horizontal = 20.dp, vertical = 16.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            Icon(estilo.icono, contentDescription = null, modifier = Modifier.size(56.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(r.label, fontSize = 30.sp, lineHeight = 32.sp, fontWeight = FontWeight.Black)
                Text(r.subtitle, fontSize = 16.sp, lineHeight = 21.sp, color = if (activa) estilo.onColor else cs.onSurface)
            }
            if (activa) Icon(Icons.Filled.CheckCircle, contentDescription = "Elegido", modifier = Modifier.size(36.dp))
        }
    }
}
