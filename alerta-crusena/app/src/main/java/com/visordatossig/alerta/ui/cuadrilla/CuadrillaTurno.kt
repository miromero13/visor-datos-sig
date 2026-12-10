package com.visordatossig.alerta.ui.cuadrilla

import android.Manifest
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.Navigation
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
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
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.cuadrilla.CuadrillaMessages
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
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.report.CameraCapture
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import java.util.Locale

// =================================================================================================================
// 02 · Turno en una pantalla — pantalla 1: mapa del turno + hoja «Órdenes de hoy»
// =================================================================================================================

@Composable
internal fun TurnoOrdenes(mapStyleUrl: String, ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val density = LocalDensity.current
    val reducido = movimientoReducido()
    var altoHoja by remember { mutableIntStateOf(0) }
    val seleccion = ui.orders.getOrNull(ui.focusedIndex.coerceIn(0, (ui.orders.size - 1).coerceAtLeast(0)))
    val puntos = remember(ui.orders) { ordenesEnMapa(ui.orders) }
    val inicial = remember { ui.orders.firstNotNullOfOrNull { it.incidente }?.let { MapCamera(LatLon(it.lat, it.lon), 14.0) } }
    val foco = remember(seleccion?.id, seleccion?.incidente?.id) {
        seleccion?.incidente?.let { MapFocus.Point(LatLon(it.lat, it.lon), 15.5) }
    }

    Box(Modifier.fillMaxSize()) {
        AlertaMap(
            styleUrl = mapStyleUrl,
            modifier = Modifier.fillMaxSize().semantics {
                contentDescription = "Mapa del turno con ${ui.orders.size} órdenes propias"
            },
            attributionPadding = Modifier.padding(bottom = with(density) { altoHoja.toDp() }),
            initialCamera = inicial,
            overlays = MapOverlays(incidents = puntos),
            focus = foco,
            onIncidentClick = { inc ->
                ui.orders.indexOfFirst { it.incidente?.id == inc.id }.takeIf { it >= 0 }?.let(viewModel::focusOrder)
            },
        )

        // Barra flotante del turno (`.topbar .shift` del 02).
        Column(
            Modifier.align(Alignment.TopCenter).fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            CabeceraTurno(ui, onCola = viewModel::openQueue, onActualizar = viewModel::refreshOrders)
        }

        // Hoja inferior «Órdenes de hoy».
        Surface(
            color = MaterialTheme.colorScheme.background,
            shape = Medidas.Hoja,
            shadowElevation = 12.dp,
            border = if (LocalAlertaColors.current.oscuro) BorderStroke(1.dp, LocalAlertaColors.current.panelBorde) else null,
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .heightIn(max = 520.dp)
                .onSizeChanged { altoHoja = it.height },
        ) {
            Column(
                Modifier
                    .verticalScroll(rememberScrollState())
                    .padding(bottom = 12.dp)
                    .then(if (reducido) Modifier else Modifier.animateContentSize()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Agarre()
                Row(Modifier.fillMaxWidth().padding(horizontal = 18.dp), verticalAlignment = Alignment.Bottom) {
                    Text(
                        "Órdenes de hoy",
                        fontSize = 19.sp,
                        fontWeight = FontWeight.ExtraBold,
                        modifier = Modifier.weight(1f).semantics { heading() },
                    )
                    Text("solo las tuyas", color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 13.sp)
                }
                SelectorModo(ui.modo, viewModel::setModo, grande = false, modifier = Modifier.padding(horizontal = 16.dp))
                // Turno con GPS (S29, D1): «Iniciar turno» / «Terminar turno».
                TarjetaTurno(grande = false, modifier = Modifier.padding(horizontal = 16.dp))
                Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    AvisoMensaje(ui, grande = false, onCerrar = viewModel::dismissMessage)
                    ui.error?.let {
                        Aviso(TipoAviso.Error, "No pudimos cargar tus órdenes", it, grande = false, accion = "Volver a intentar", onAccion = viewModel::refreshOrders)
                    }
                }
                when {
                    ui.loading && ui.orders.isEmpty() -> CargandoOrdenes()
                    ui.orders.isEmpty() && ui.error == null -> SinOrdenesTurno(onActualizar = viewModel::refreshOrders)
                    ui.orders.isNotEmpty() -> {
                        FichasDeOrdenes(ui.orders, ui.focusedIndex, reducido, onElegir = viewModel::focusOrder)
                        seleccion?.let { o ->
                            Button(
                                onClick = { viewModel.openOrder(o) },
                                modifier = Modifier.padding(horizontal = 16.dp).fillMaxWidth().heightIn(min = Medidas.BotonTurno),
                                shape = Medidas.Pildora,
                            ) {
                                Icon(Icons.Filled.Navigation, contentDescription = null)
                                Text(
                                    "  Abrir orden ${ui.focusedIndex + 1} · ir ahora",
                                    fontSize = 17.sp,
                                    fontWeight = FontWeight.ExtraBold,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Agarre() {
    Box(Modifier.fillMaxWidth().padding(top = 8.dp), contentAlignment = Alignment.Center) {
        Box(Modifier.width(44.dp).height(5.dp).background(MaterialTheme.colorScheme.outlineVariant, Medidas.Pildora))
    }
}

/** Tarjeta flotante del turno: cantidad de órdenes, estado de envíos (abre la pila) y actualizar. */
@Composable
private fun CabeceraTurno(ui: CuadrillaUi, onCola: () -> Unit, onActualizar: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Surface(
        color = if (c.oscuro) c.vidrio else cs.background,
        shape = RoundedCornerShape(20.dp),
        border = BorderStroke(1.dp, if (c.oscuro) c.panelBorde else cs.outlineVariant),
        shadowElevation = 6.dp,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            Modifier.padding(start = 16.dp, end = 6.dp, top = 8.dp, bottom = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Column(Modifier.weight(1f)) {
                Text(
                    when {
                        ui.loading && ui.orders.isEmpty() -> "Turno · cargando…"
                        ui.orders.size == 1 -> "Turno · 1 orden"
                        else -> "Turno · ${ui.orders.size} órdenes"
                    },
                    fontSize = 17.sp,
                    fontWeight = FontWeight.ExtraBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text("Órdenes asignadas a tu cuadrilla", color = cs.onSurfaceVariant, fontSize = 13.sp, maxLines = 1)
            }
            PildoraSync(ui, onCola)
            IconButton(onClick = onActualizar, enabled = !ui.loading, modifier = Modifier.size(48.dp)) {
                if (ui.loading) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp, color = cs.primary)
                else Icon(Icons.Filled.Refresh, contentDescription = "Actualizar órdenes")
            }
        }
    }
}

/** `.sync` del 02: punto de estado + texto; abre la pila de envíos. */
@Composable
private fun PildoraSync(ui: CuadrillaUi, onCola: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val conError = ui.unsent.any { it.estado == QueueState.REJECTED }
    val pendientes = ui.unsent.size
    val (punto, texto, icono) = when {
        conError -> Triple(cs.error, "Error", Icons.Filled.ErrorOutline)
        pendientes > 0 -> Triple(c.reporte, "$pendientes por enviar", Icons.Filled.CloudQueue)
        else -> Triple(c.exito, "Al día", Icons.Filled.CloudDone)
    }
    Surface(
        color = cs.surfaceContainerLow,
        shape = Medidas.Pildora,
        border = BorderStroke(1.dp, if (conError) cs.error else cs.outlineVariant),
        modifier = Modifier
            .heightIn(min = 48.dp)
            .clickable(role = Role.Button, onClickLabel = "Ver la pila de envíos", onClick = onCola)
            .semantics { contentDescription = "Envíos: $texto. Abrir la pila de envíos" },
    ) {
        Row(
            Modifier.padding(horizontal = 12.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Box(Modifier.size(10.dp).background(punto, Medidas.Pildora))
            Icon(icono, contentDescription = null, modifier = Modifier.size(16.dp))
            Text(texto, fontWeight = FontWeight.Bold, fontSize = 13.sp)
        }
    }
}

@Composable
private fun FichasDeOrdenes(ordenes: List<OrdenCuadrilla>, seleccion: Int, reducido: Boolean, onElegir: (Int) -> Unit) {
    val lista = rememberLazyListState()
    LaunchedEffect(seleccion) {
        if (seleccion in ordenes.indices) {
            if (reducido) lista.scrollToItem(seleccion) else lista.animateScrollToItem(seleccion)
        }
    }
    LazyRow(
        state = lista,
        contentPadding = PaddingValues(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        modifier = Modifier.fillMaxWidth().selectableGroup(),
    ) {
        itemsIndexed(ordenes, key = { _, o -> o.id }) { index, orden ->
            FichaOrden(orden, index + 1, index == seleccion, onClick = { onElegir(index) })
        }
    }
}

/** `.ochip` del 02. */
@Composable
private fun FichaOrden(orden: OrdenCuadrilla, n: Int, activa: Boolean, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Surface(
        color = if (activa) c.acentoSuave else cs.background,
        shape = Medidas.Ficha,
        border = BorderStroke(if (activa) 2.5.dp else 1.5.dp, if (activa) cs.primary else cs.outlineVariant),
        modifier = Modifier
            .width(250.dp)
            .heightIn(min = 118.dp)
            .selectable(selected = activa, role = Role.RadioButton, onClick = onClick),
    ) {
        Column(Modifier.padding(horizontal = 14.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                NumeroOrden(n, activa)
                Text(
                    orden.codigo() ?: orden.tipo,
                    color = cs.onSurfaceVariant,
                    fontFamily = FontFamily.Monospace,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                PrioridadChip(orden.prioridad)
            }
            Text(orden.titulo(), fontWeight = FontWeight.ExtraBold, fontSize = 16.sp, lineHeight = 20.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
            orden.lugar()?.let {
                Text(it, color = cs.onSurfaceVariant, fontSize = 13.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            if (orden.estado.equals("Observada", ignoreCase = true)) {
                Text("Observada · ${etiquetaResultado(orden.ultimoResultado) ?: "seguimiento"}", color = c.onAviso, fontSize = 12.sp, fontWeight = FontWeight.Bold)
            }
        }
    }
}

@Composable
private fun CargandoOrdenes() {
    val cs = MaterialTheme.colorScheme
    val reducido = movimientoReducido()
    // Pulso del esqueleto (`.skel` del 02); fijo si el teléfono tiene las animaciones desactivadas.
    val pulso = if (reducido) 1f else {
        val t = rememberInfiniteTransition(label = "esqueleto")
        val a by t.animateFloat(1f, 0.5f, infiniteRepeatable(tween(700), RepeatMode.Reverse), label = "pulso")
        a
    }
    Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            CircularProgressIndicator(Modifier.size(20.dp), color = cs.primary, strokeWidth = 2.5.dp)
            Text("Cargando órdenes…", fontWeight = FontWeight.Bold, fontSize = 16.sp)
        }
        repeat(2) {
            Box(
                Modifier.fillMaxWidth().height(64.dp)
                    .alpha(pulso)
                    .background(cs.surfaceContainerLow, Medidas.Ficha),
            )
        }
    }
}

@Composable
private fun SinOrdenesTurno(onActualizar: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    Column(Modifier.padding(horizontal = 18.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text("Sin órdenes asignadas", fontSize = 20.sp, fontWeight = FontWeight.ExtraBold)
        Text(
            "Cuando te asignen una orden aparece como ficha acá y como punto en el mapa.",
            color = cs.onSurfaceVariant,
            fontSize = 14.sp,
            lineHeight = 20.sp,
        )
        OutlinedButton(
            onClick = onActualizar,
            modifier = Modifier.fillMaxWidth().heightIn(min = Medidas.BotonTurno),
            shape = Medidas.Pildora,
            border = BorderStroke(1.5.dp, cs.outline),
        ) { Text("Actualizar", color = cs.onSurface, fontWeight = FontWeight.Bold, fontSize = 16.sp) }
    }
}

// =================================================================================================================
// Hoja de la orden (mapa arriba, hoja con radio 24 encima)
// =================================================================================================================

@Composable
private fun MapaConHoja(
    mapStyleUrl: String,
    orden: OrdenCuadrilla,
    ruta: List<LatLon>,
    altoMapa: Dp,
    contenido: @Composable () -> Unit,
) {
    val inc = orden.incidente
    val foco = remember(orden.id, ruta.size) {
        when {
            ruta.size >= 2 -> MapFocus.Bounds(ruta)
            inc != null -> MapFocus.Point(LatLon(inc.lat, inc.lon), 16.0)
            else -> null
        }
    }
    val puntos = remember(orden.id, inc) { ordenesEnMapa(listOf(orden)) }
    Box(Modifier.fillMaxSize()) {
        if (inc != null) {
            AlertaMap(
                styleUrl = mapStyleUrl,
                modifier = Modifier.fillMaxWidth().height(altoMapa + 24.dp).semantics {
                    contentDescription = "Mapa con la ubicación de la orden${if (ruta.size >= 2) " y la ruta segura" else ""}"
                },
                initialCamera = MapCamera(LatLon(inc.lat, inc.lon), 16.0),
                overlays = MapOverlays(incidents = puntos, route = ruta),
                focus = foco,
            )
        }
        Surface(
            color = MaterialTheme.colorScheme.background,
            shape = Medidas.Hoja,
            shadowElevation = 12.dp,
            border = if (LocalAlertaColors.current.oscuro) BorderStroke(1.dp, LocalAlertaColors.current.panelBorde) else null,
            modifier = Modifier.fillMaxSize().padding(top = if (inc != null) altoMapa else 0.dp),
        ) {
            Column(
                Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 20.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Agarre()
                contenido()
            }
        }
    }
}

@Composable
private fun EncabezadoOrden(orden: OrdenCuadrilla, extra: String? = null, gpsListo: Boolean = false) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Column(Modifier.padding(horizontal = 18.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                listOfNotNull(orden.codigo(), orden.tipo, extra).joinToString(" · "),
                color = cs.onSurfaceVariant,
                fontFamily = FontFamily.Monospace,
                fontWeight = FontWeight.SemiBold,
                fontSize = 12.sp,
                modifier = Modifier.weight(1f, fill = false),
            )
            if (gpsListo) {
                Surface(color = c.exitoSuave, contentColor = c.exito, shape = Medidas.Pildora) {
                    Text("GPS listo", fontWeight = FontWeight.Bold, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 9.dp, vertical = 3.dp))
                }
            }
            PrioridadChip(orden.prioridad)
        }
        Text(orden.titulo(), fontSize = 20.sp, lineHeight = 24.sp, fontWeight = FontWeight.ExtraBold, modifier = Modifier.semantics { heading() })
    }
}

@Composable
internal fun TurnoOrden(mapStyleUrl: String, detail: OrderDetailUi, viewModel: CuadrillaViewModel) {
    val context = LocalContext.current
    val cs = MaterialTheme.colorScheme
    val orden = detail.order
    val permisoUbicacion = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.recomputeRoute()
    }
    val ruta = (detail.route as? RouteOutcome.Found)?.geometry.orEmpty()

    Column(Modifier.fillMaxSize()) {
        CuadrillaBarra(orden.resumen(), "Volver a mis órdenes", viewModel::backToOrders, grande = false)
        MapaConHoja(mapStyleUrl, orden, ruta, altoMapa = 230.dp) {
            EncabezadoOrden(orden, extra = orden.estado)
            Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                if (detail.loadingDetail) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp, color = cs.primary)
                        Text("Actualizando la orden…", color = cs.onSurfaceVariant, fontSize = 13.sp)
                    }
                }
                detail.detailError?.let { Aviso(TipoAviso.Error, "No pudimos actualizar la orden", it, grande = false) }
                TarjetaRuta(detail, grande = false) {
                    if (context.hasLocationPermission()) viewModel.recomputeRoute() else permisoUbicacion.launch(LOCATION_PERMISSIONS)
                }
                DatosOrden(orden, grande = false)
                if (orden.abierta) {
                    Button(
                        onClick = viewModel::startExecution,
                        modifier = Modifier.fillMaxWidth().heightIn(min = Medidas.BotonTurno),
                        shape = Medidas.Pildora,
                    ) { Text("Llegué al sitio · registrar ejecución", fontSize = 17.sp, fontWeight = FontWeight.ExtraBold) }
                } else {
                    Aviso(TipoAviso.Info, "Orden ${orden.estado.lowercase(Locale.ROOT)}", "Esta orden ya no admite ejecuciones.", grande = false)
                }
            }
        }
    }
}

/** Indicaciones, reporte y ejecuciones previas (reales, de la API). */
@Composable
internal fun DatosOrden(orden: OrdenCuadrilla, grande: Boolean) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Surface(
        color = cs.surfaceContainerLow,
        shape = if (grande) Medidas.Grande else Medidas.Ficha,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(if (grande) 18.dp else 14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Fila("Indicaciones", orden.indicaciones?.takeIf { it.isNotBlank() } ?: "Sin indicaciones", grande)
            orden.incidente?.descripcion?.takeIf { it.isNotBlank() }?.let { Fila("Reporte", it, grande) }
            RouteFormat.dateTime(orden.fechaAsignacion)?.let { Fila("Asignada", it, grande) }
            if (orden.ejecuciones.isNotEmpty()) {
                Fila(
                    "Ejecuciones previas",
                    "${orden.ejecuciones.size} · última: ${etiquetaResultado(orden.ejecuciones.last().resultado)}",
                    grande,
                    color = c.info,
                )
            }
        }
    }
}

@Composable
private fun Fila(etiqueta: String, valor: String, grande: Boolean, color: androidx.compose.ui.graphics.Color? = null) {
    val cs = MaterialTheme.colorScheme
    Column {
        Text(etiqueta, color = cs.onSurfaceVariant, fontSize = if (grande) 15.sp else 12.sp, fontWeight = FontWeight.Bold)
        Text(valor, color = color ?: cs.onSurface, fontSize = if (grande) 19.sp else 15.sp, lineHeight = if (grande) 25.sp else 20.sp, fontWeight = FontWeight.SemiBold)
    }
}

// =================================================================================================================
// Pantallas 3 y 4 del 02: evidencia y resultado en la hoja + «Mantener para cerrar»
// =================================================================================================================

@Composable
internal fun TurnoEjecucion(mapStyleUrl: String, form: ExecutionFormUi, viewModel: CuadrillaViewModel) {
    val context = LocalContext.current
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    var camaraAbierta by rememberSaveable { mutableStateOf(false) }
    val permisoCamara = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> camaraAbierta = ok }
    val permisoUbicacion = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.captureGps()
    }

    if (camaraAbierta) {
        BackHandler { camaraAbierta = false }
        CameraCapture(onCaptured = { file -> camaraAbierta = false; viewModel.onPhotoCaptured(file) }, onCancel = { camaraAbierta = false })
        return
    }

    val faltantes = ReglasEjecucion.faltantes(form)
    Column(Modifier.fillMaxSize()) {
        CuadrillaBarra("Cerrar la orden", "Volver a la orden", viewModel::backToDetail, grande = false)
        MapaConHoja(mapStyleUrl, form.order, emptyList(), altoMapa = 150.dp) {
            EncabezadoOrden(form.order, extra = "Cierre", gpsListo = form.gps != null)

            Seccion("Evidencia")
            Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (form.photoPath != null) {
                    FotoEvidencia(form.photoPath, alto = 190.dp)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(
                            onClick = { permisoCamara.launch(Manifest.permission.CAMERA) },
                            enabled = !form.processingPhoto,
                            modifier = Modifier.weight(1f).heightIn(min = 48.dp),
                            shape = Medidas.Pildora,
                        ) { Text("Sacar otra", color = cs.onSurface, fontWeight = FontWeight.Bold) }
                        OutlinedButton(
                            onClick = viewModel::removePhoto,
                            modifier = Modifier.weight(1f).heightIn(min = 48.dp),
                            shape = Medidas.Pildora,
                            border = BorderStroke(1.5.dp, cs.error),
                        ) { Text("Quitar foto", color = cs.error, fontWeight = FontWeight.Bold) }
                    }
                } else {
                    Surface(
                        color = cs.surfaceContainerLow,
                        shape = Medidas.Ficha,
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(130.dp)
                            .border(2.dp, cs.outline, Medidas.Ficha)
                            .clickable(enabled = !form.processingPhoto, role = Role.Button, onClickLabel = "Abrir la cámara") {
                                permisoCamara.launch(Manifest.permission.CAMERA)
                            },
                    ) {
                        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
                            if (form.processingPhoto) CircularProgressIndicator(Modifier.size(32.dp), color = cs.primary)
                            else Icon(Icons.Filled.PhotoCamera, contentDescription = null, tint = cs.primary, modifier = Modifier.size(34.dp))
                            Text(
                                if (form.processingPhoto) "Preparando foto…" else "Sacá la foto de evidencia (opcional)",
                                color = cs.primary,
                                fontWeight = FontWeight.Bold,
                                fontSize = 15.sp,
                                textAlign = TextAlign.Center,
                            )
                        }
                    }
                }
                form.photoError?.let { Text(it, color = cs.error, fontWeight = FontWeight.Bold, fontSize = 14.sp) }
            }

            Seccion("Resultado")
            ResultadoSegmentado(form.resultado, onElegir = viewModel::selectResult)
            form.resultado?.let {
                Text(it.subtitle, color = cs.onSurfaceVariant, fontSize = 13.sp, modifier = Modifier.padding(horizontal = 18.dp))
            }

            CampoObservacion(form, viewModel::setObservation, grande = false, modifier = Modifier.padding(horizontal = 16.dp))

            FilaGps(form, grande = false, modifier = Modifier.padding(horizontal = 16.dp)) {
                if (context.hasLocationPermission()) viewModel.captureGps() else permisoUbicacion.launch(LOCATION_PERMISSIONS)
            }

            // Resumen (`.sum2`) y lo que falta (`.need`).
            Surface(color = cs.surfaceContainerLow, shape = Medidas.Ficha, modifier = Modifier.padding(horizontal = 16.dp).fillMaxWidth()) {
                Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Resumen("Resultado", form.resultado?.label ?: "Sin elegir")
                    Resumen("Foto", if (form.photoPath != null) "1 foto" else "Sin foto")
                    Resumen("Posición", form.gps?.let { String.format(Locale.ROOT, "%.5f, %.5f", it.lat, it.lon) } ?: "Sin GPS")
                    Resumen("Observación", form.observacion.trim().ifEmpty { "Sin observación" })
                }
            }
            ReglasEjecucion.textoFaltantes(faltantes)?.let {
                Text(it, color = cs.error, fontWeight = FontWeight.Bold, fontSize = 14.sp, modifier = Modifier.padding(horizontal = 18.dp))
            }
            form.error?.let { Aviso(TipoAviso.Error, "No se pudo cerrar", it, grande = false, modifier = Modifier.padding(horizontal = 16.dp)) }

            MantenerParaCerrarBoton(
                habilitado = faltantes.isEmpty(),
                enviando = form.submitting,
                onConfirmar = viewModel::submitExecution,
                modifier = Modifier.padding(horizontal = 16.dp),
            )
            Spacer(Modifier.height(4.dp))
            Text(
                "Sin señal, queda guardado en el teléfono y se envía una sola vez al volver la señal.",
                color = c.info,
                fontSize = 13.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth().padding(horizontal = 18.dp),
            )
        }
    }
}

@Composable
private fun Seccion(texto: String) {
    Text(
        texto,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        fontWeight = FontWeight.Bold,
        fontSize = 13.sp,
        modifier = Modifier.padding(horizontal = 18.dp).semantics { heading() },
    )
}

@Composable
private fun Resumen(etiqueta: String, valor: String) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(etiqueta, color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 14.sp, modifier = Modifier.width(96.dp))
        Text(valor, fontWeight = FontWeight.Bold, fontSize = 14.sp, maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
    }
}

/** `.segr` del 02: tres botones de radio con ícono y texto. */
@Composable
private fun ResultadoSegmentado(seleccion: ExecutionResult?, onElegir: (ExecutionResult) -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Row(
        Modifier.padding(horizontal = 16.dp).fillMaxWidth().selectableGroup(),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        ExecutionResult.entries.forEach { r ->
            val activo = r == seleccion
            val estilo = estiloResultado(r)
            Surface(
                color = if (activo) c.acentoSuave else cs.background,
                shape = RoundedCornerShape(16.dp),
                border = BorderStroke(if (activo) 2.5.dp else 1.5.dp, if (activo) cs.primary else cs.outlineVariant),
                modifier = Modifier
                    .weight(1f)
                    .heightIn(min = 64.dp)
                    .selectable(selected = activo, role = Role.RadioButton, onClick = { onElegir(r) }),
            ) {
                Column(
                    Modifier.padding(vertical = 8.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.Center,
                ) {
                    Icon(estilo.icono, contentDescription = null, tint = if (r == ExecutionResult.Observado) cs.onSurface else estilo.color, modifier = Modifier.size(22.dp))
                    Text(r.label, fontWeight = FontWeight.Bold, fontSize = 14.sp, textAlign = TextAlign.Center)
                }
            }
        }
    }
}

/** Observación opcional con contador y aviso al llegar al máximo (500, igual que la API). */
@Composable
internal fun CampoObservacion(form: ExecutionFormUi, onChange: (String) -> Unit, grande: Boolean, modifier: Modifier = Modifier) {
    val cs = MaterialTheme.colorScheme
    val alMaximo = form.observacion.length >= CuadrillaMessages.MAX_OBSERVACION
    OutlinedTextField(
        value = form.observacion,
        onValueChange = onChange,
        label = { Text("Observación (opcional)", fontSize = if (grande) 18.sp else 14.sp) },
        placeholder = { Text("Contá qué encontraste o qué falta hacer", fontSize = if (grande) 18.sp else 15.sp) },
        supportingText = {
            Row(Modifier.fillMaxWidth()) {
                Text(
                    if (alMaximo) "Llegaste al máximo de ${CuadrillaMessages.MAX_OBSERVACION} caracteres." else "",
                    color = cs.error,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                Text("${form.observacion.length}/${CuadrillaMessages.MAX_OBSERVACION}")
            }
        },
        isError = alMaximo,
        textStyle = MaterialTheme.typography.bodyLarge.copy(fontSize = if (grande) 19.sp else 16.sp),
        shape = if (grande) RoundedCornerShape(20.dp) else RoundedCornerShape(14.dp),
        minLines = if (grande) 3 else 2,
        maxLines = 5,
        modifier = modifier.fillMaxWidth(),
    )
}

/** GPS de la ejecución (opcional: lat y lon juntas o ninguna). */
@Composable
internal fun FilaGps(form: ExecutionFormUi, grande: Boolean, modifier: Modifier = Modifier, onActualizar: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Icon(Icons.Filled.MyLocation, contentDescription = null, tint = if (form.gps != null) c.exito else cs.onSurfaceVariant, modifier = Modifier.size(if (grande) 28.dp else 20.dp))
            Text(
                form.gps?.let { String.format(Locale.ROOT, "GPS: %.5f, %.5f", it.lat, it.lon) } ?: "GPS sin capturar (opcional)",
                color = if (form.gps != null) c.exito else cs.onSurfaceVariant,
                fontWeight = FontWeight.Bold,
                fontSize = if (grande) 18.sp else 14.sp,
                modifier = Modifier.weight(1f),
            )
            TextButton(onClick = onActualizar, enabled = !form.locating, modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp)) {
                Text(if (form.locating) "Buscando…" else "Actualizar", fontWeight = FontWeight.Bold, fontSize = if (grande) 18.sp else 14.sp)
            }
        }
        form.gpsMessage?.let { Text(it, color = cs.error, fontSize = if (grande) 16.sp else 13.sp, fontWeight = FontWeight.SemiBold) }
    }
}
