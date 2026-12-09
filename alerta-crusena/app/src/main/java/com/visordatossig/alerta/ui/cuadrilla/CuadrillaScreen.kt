package com.visordatossig.alerta.ui.cuadrilla

import android.Manifest
import android.graphics.BitmapFactory
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.Navigation
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.ReportProblem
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
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.cuadrilla.CuadrillaMessages
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.map.MapOverlays
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.report.QueueState
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.report.CameraCapture
import com.visordatossig.alerta.ui.theme.MisionTheme
import com.visordatossig.alerta.ui.theme.ModoMision
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.Locale

/**
 * Modo Cuadrilla (Etapa 7, PT-27): dirección **01 Modo misión** (alto contraste oscuro, acento ámbar, objetivos >= 60 dp)
 * con **03 Manos libres** (botones grandes y una orden por vez) como opción.
 */
@Composable
fun CuadrillaScreen(
    mapStyleUrl: String,
    onOwnsTopBar: (Boolean) -> Unit = {},
    viewModel: CuadrillaViewModel = hiltViewModel(),
) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val ownsTopBar by rememberUpdatedState(onOwnsTopBar)
    LaunchedEffect(ui.pane) { ownsTopBar(ui.pane.ownsTopBar) }
    DisposableEffect(Unit) { onDispose { ownsTopBar(false) } }

    MisionTheme {
        Box(Modifier.fillMaxSize().background(ModoMision.Bg)) {
            when (ui.pane) {
                CuadrillaPane.Orders -> OrdersBriefingScreen(ui, viewModel)
                CuadrillaPane.Detail -> {
                    BackHandler(onBack = viewModel::backToOrders)
                    ui.detail?.let { OrderDetailScreen(mapStyleUrl, it, ui.handsFree, viewModel) }
                }
                CuadrillaPane.Execute -> {
                    BackHandler(onBack = viewModel::backToDetail)
                    ui.execution?.let { ExecutionScreen(it, ui.handsFree, viewModel) }
                }
                CuadrillaPane.Queue -> {
                    BackHandler(onBack = viewModel::backToOrders)
                    QueueScreen(ui, viewModel)
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun OrdersBriefingScreen(ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val big = ui.handsFree
    val corner = if (big) 28.dp else 10.dp

    Column(Modifier.fillMaxSize()) {
        // Barra de controles del turno: modo Manos libres + cola sin conexión.
        Surface(color = ModoMision.Surface, border = BorderStroke(1.dp, ModoMision.Line), modifier = Modifier.fillMaxWidth()) {
            Column(Modifier.padding(horizontal = 14.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(
                    Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text(
                        "Botones grandes (manos libres)",
                        color = ModoMision.Text,
                        fontWeight = FontWeight.Bold,
                        fontSize = if (big) 18.sp else 15.sp,
                        modifier = Modifier.weight(1f),
                    )
                    Switch(checked = big, onCheckedChange = viewModel::setHandsFree)
                }
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(
                        onClick = viewModel::openQueue,
                        modifier = Modifier.weight(1f).heightIn(min = if (big) 60.dp else 48.dp),
                        shape = RoundedCornerShape(corner),
                        border = BorderStroke(2.dp, if (ui.unsent.isNotEmpty()) ModoMision.Accent else ModoMision.LineStrong),
                    ) {
                        Icon(Icons.Filled.CloudQueue, contentDescription = null, tint = ModoMision.Text)
                        Text(
                            if (ui.unsent.isEmpty()) " Cola sin señal (0)" else " Cola sin señal (${ui.unsent.size})",
                            color = ModoMision.Text,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                    OutlinedButton(
                        onClick = viewModel::refreshOrders,
                        modifier = Modifier.heightIn(min = if (big) 60.dp else 48.dp),
                        shape = RoundedCornerShape(corner),
                        border = BorderStroke(2.dp, ModoMision.LineStrong),
                    ) {
                        Icon(Icons.Filled.Refresh, contentDescription = "Actualizar órdenes", tint = ModoMision.Text)
                    }
                }
            }
        }

        PullToRefreshBox(isRefreshing = ui.loading, onRefresh = viewModel::refreshOrders, modifier = Modifier.fillMaxSize()) {
            LazyColumn(
                Modifier.fillMaxSize().padding(horizontal = 14.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                item { Spacer(Modifier.height(4.dp)) }
                ui.message?.let { msg ->
                    item {
                        MissionBanner(text = msg, isError = false, onDismiss = viewModel::dismissMessage)
                    }
                }
                ui.error?.let { err ->
                    item {
                        MissionBanner(text = err, isError = true, onRetry = viewModel::refreshOrders)
                    }
                }
                when {
                    ui.loading && ui.orders.isEmpty() -> item {
                        Row(
                            Modifier.padding(16.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            CircularProgressIndicator(Modifier.size(28.dp), color = ModoMision.Accent)
                            Text("Cargando tus órdenes…", color = ModoMision.Text, fontSize = if (big) 22.sp else 16.sp)
                        }
                    }
                    !ui.loading && ui.error == null && ui.orders.isEmpty() -> item {
                        Surface(
                            color = ModoMision.Surface,
                            shape = RoundedCornerShape(corner),
                            border = BorderStroke(2.dp, ModoMision.Line),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                                Text("No tenés órdenes abiertas", color = ModoMision.Text, fontSize = if (big) 28.sp else 20.sp, fontWeight = FontWeight.ExtraBold)
                                Text(
                                    "Cuando te asignen una orden de drenaje va a aparecer acá. Deslizá hacia abajo o tocá actualizar.",
                                    color = ModoMision.Muted,
                                    fontSize = if (big) 18.sp else 14.sp,
                                )
                            }
                        }
                    }
                    big && ui.orders.isNotEmpty() -> {
                        val order = ui.orders[ui.focusedIndex.coerceIn(0, ui.orders.lastIndex)]
                        item {
                            HandsFreeOrderCard(
                                order = order,
                                index = ui.focusedIndex + 1,
                                total = ui.orders.size,
                                onOpen = { viewModel.openOrder(order) },
                                onNext = viewModel::nextFocusedOrder,
                            )
                        }
                    }
                    else -> {
                        itemsIndexed(ui.orders, key = { _, o -> o.id }) { index, order ->
                            MissionOrderCard(
                                order = order,
                                isFirst = index == 0,
                                onOpen = { viewModel.openOrder(order) },
                            )
                        }
                    }
                }
                item { Spacer(Modifier.height(16.dp)) }
            }
        }
    }
}

@Composable
private fun MissionOrderCard(order: OrdenCuadrilla, isFirst: Boolean, onOpen: () -> Unit) {
    Surface(
        color = ModoMision.Surface,
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(2.dp, if (isFirst) ModoMision.LineStrong else ModoMision.Line),
        modifier = Modifier.fillMaxWidth().clickable(role = Role.Button, onClick = onOpen),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                PriorityBadge(order.prioridad)
                Text(order.estado.uppercase(Locale.ROOT), color = ModoMision.Muted, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                order.incidente?.codigoSeguimiento?.let {
                    Text("· $it", color = ModoMision.Muted, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                }
            }
            Text(
                order.incidente?.tipo ?: "Orden ${order.tipo}",
                color = ModoMision.Text,
                fontSize = 20.sp,
                fontWeight = FontWeight.ExtraBold,
            )
            order.indicaciones?.takeIf { it.isNotBlank() }?.let {
                Text(it, color = ModoMision.Text, fontSize = 15.sp)
            }
            order.incidente?.descripcion?.takeIf { it.isNotBlank() }?.let {
                Text(it, color = ModoMision.Muted, fontSize = 14.sp)
            }
            RouteFormat.dateTime(order.fechaAsignacion)?.let {
                Text("Asignada: $it", color = ModoMision.Muted, fontSize = 13.sp)
            }
            Button(
                onClick = onOpen,
                modifier = Modifier.fillMaxWidth().heightIn(min = 60.dp),
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (isFirst) ModoMision.Accent else ModoMision.Surface2,
                    contentColor = if (isFirst) ModoMision.OnAccent else ModoMision.Text,
                ),
            ) {
                Icon(Icons.Filled.Navigation, contentDescription = null)
                Text(if (isFirst) " Ir a la orden" else " Abrir orden", fontSize = 18.sp, fontWeight = FontWeight.ExtraBold)
            }
        }
    }
}

@Composable
private fun HandsFreeOrderCard(
    order: OrdenCuadrilla,
    index: Int,
    total: Int,
    onOpen: () -> Unit,
    onNext: () -> Unit,
) {
    Surface(
        color = ModoMision.Surface,
        shape = RoundedCornerShape(28.dp),
        border = BorderStroke(3.dp, ModoMision.LineStrong),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
                PriorityBadge(order.prioridad, big = true)
                Text("ORDEN $index DE $total", color = ModoMision.Muted, fontSize = 15.sp, fontWeight = FontWeight.Bold)
            }
            Text(
                order.incidente?.tipo ?: "Orden ${order.tipo}",
                color = ModoMision.Text,
                fontSize = 32.sp,
                lineHeight = 36.sp,
                fontWeight = FontWeight.Black,
            )
            order.indicaciones?.takeIf { it.isNotBlank() }?.let {
                Text(it, color = ModoMision.Text, fontSize = 20.sp, lineHeight = 26.sp)
            }
            order.incidente?.codigoSeguimiento?.let {
                Text(it, color = ModoMision.Muted, fontSize = 16.sp, fontWeight = FontWeight.Bold)
            }
            Button(
                onClick = onOpen,
                modifier = Modifier.fillMaxWidth().heightIn(min = 112.dp),
                shape = RoundedCornerShape(28.dp),
                colors = ButtonDefaults.buttonColors(containerColor = ModoMision.Accent, contentColor = ModoMision.OnAccent),
            ) {
                Text("IR A LA ORDEN", fontSize = 28.sp, fontWeight = FontWeight.Black)
            }
            if (total > 1) {
                OutlinedButton(
                    onClick = onNext,
                    modifier = Modifier.fillMaxWidth().heightIn(min = 72.dp),
                    shape = RoundedCornerShape(28.dp),
                    border = BorderStroke(3.dp, ModoMision.Text),
                ) {
                    Text("Siguiente orden ($index/$total)", color = ModoMision.Text, fontSize = 20.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun OrderDetailScreen(
    mapStyleUrl: String,
    detail: OrderDetailUi,
    handsFree: Boolean,
    viewModel: CuadrillaViewModel,
) {
    val context = LocalContext.current
    val order = detail.order
    val inc = order.incidente
    val corner = if (handsFree) 28.dp else 10.dp
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.recomputeRoute()
    }

    val routePoints = (detail.route as? RouteOutcome.Found)?.geometry.orEmpty()
    val focus = when {
        routePoints.size >= 2 -> MapFocus.Bounds(routePoints)
        inc != null -> MapFocus.Point(LatLon(inc.lat, inc.lon), 16.0)
        else -> null
    }
    val overlayIncident = inc?.let {
        listOf(
            PublicIncident(
                id = it.id,
                lat = it.lat,
                lon = it.lon,
                tipo = it.tipo,
                categoria = it.categoria,
                estado = it.estado,
                derivadoA = null,
                vigenteHasta = it.vigenteHasta,
            )
        )
    }.orEmpty()

    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text(order.resumen(), maxLines = 1) },
            navigationIcon = {
                IconButton(onClick = viewModel::backToOrders) {
                    Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver a mis órdenes")
                }
            },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = ModoMision.Surface,
                titleContentColor = ModoMision.Text,
                navigationIconContentColor = ModoMision.Text,
            ),
        )
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (inc != null) {
                Box(
                    Modifier
                        .fillMaxWidth()
                        .height(if (handsFree) 240.dp else 280.dp)
                        .background(ModoMision.Surface, RoundedCornerShape(corner)),
                ) {
                    AlertaMap(
                        styleUrl = mapStyleUrl,
                        modifier = Modifier.fillMaxSize(),
                        initialCamera = MapCamera(LatLon(inc.lat, inc.lon), 16.0),
                        overlays = MapOverlays(incidents = overlayIncident, route = routePoints),
                        focus = focus,
                    )
                }
            }

            // Tarjeta de ruta segura (en línea o sin conexión V39 con hora de la copia de restricciones).
            RouteCard(
                detail = detail,
                handsFree = handsFree,
                onRecalculate = {
                    if (context.hasLocationPermission()) viewModel.recomputeRoute()
                    else locationPermission.launch(LOCATION_PERMISSIONS)
                },
            )

            // Detalle de la orden.
            Surface(
                color = ModoMision.Surface,
                shape = RoundedCornerShape(corner),
                border = BorderStroke(2.dp, ModoMision.Line),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                        PriorityBadge(order.prioridad, big = handsFree)
                        Text(order.estado, color = ModoMision.Text, fontWeight = FontWeight.Bold)
                    }
                    order.indicaciones?.takeIf { it.isNotBlank() }?.let {
                        Text("Indicaciones: $it", color = ModoMision.Text, fontSize = if (handsFree) 19.sp else 15.sp)
                    }
                    inc?.descripcion?.takeIf { it.isNotBlank() }?.let {
                        Text("Reporte: $it", color = ModoMision.Muted, fontSize = if (handsFree) 17.sp else 14.sp)
                    }
                    if (order.ejecuciones.isNotEmpty()) {
                        Text(
                            "Ejecuciones previas: ${order.ejecuciones.size} (última: ${order.ejecuciones.last().resultado})",
                            color = ModoMision.Info,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                }
            }

            if (order.abierta) {
                Button(
                    onClick = viewModel::startExecution,
                    modifier = Modifier.fillMaxWidth().heightIn(min = if (handsFree) 96.dp else 64.dp),
                    shape = RoundedCornerShape(corner),
                    colors = ButtonDefaults.buttonColors(containerColor = ModoMision.Accent, contentColor = ModoMision.OnAccent),
                ) {
                    Text(
                        if (handsFree) "LLEGUÉ · EJECUTAR" else "Llegué al sitio · Registrar ejecución",
                        fontSize = if (handsFree) 26.sp else 18.sp,
                        fontWeight = FontWeight.Black,
                    )
                }
            }
            Spacer(Modifier.height(12.dp))
        }
    }
}

@Composable
private fun RouteCard(detail: OrderDetailUi, handsFree: Boolean, onRecalculate: () -> Unit) {
    val corner = if (handsFree) 28.dp else 10.dp
    Surface(
        color = ModoMision.Surface,
        shape = RoundedCornerShape(corner),
        border = BorderStroke(2.dp, ModoMision.LineStrong),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            when {
                detail.routing -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    CircularProgressIndicator(Modifier.size(22.dp), color = ModoMision.Accent)
                    Text("Calculando ruta segura…", color = ModoMision.Text, fontWeight = FontWeight.Bold)
                }
                detail.routeMessage != null -> Text(detail.routeMessage, color = ModoMision.Red, fontWeight = FontWeight.SemiBold)
                detail.route is RouteOutcome.Found -> {
                    val found = detail.route
                    RouteFormat.summary(found.distanceM, found.durationS)?.let {
                        Text(it, color = ModoMision.Text, fontSize = if (handsFree) 30.sp else 22.sp, fontWeight = FontWeight.Black)
                    }
                    Text(RouteFormat.motor(found.motor), color = ModoMision.Muted, fontSize = 14.sp)
                    found.offline?.let { off ->
                        Surface(color = ModoMision.Surface2, shape = RoundedCornerShape(8.dp), border = BorderStroke(2.dp, ModoMision.Info)) {
                            Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Text(RouteMessages.OFFLINE, color = ModoMision.Info, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                                RouteFormat.restrictionsAt(off.restrictionsAt)?.let {
                                    Text(it, color = ModoMision.Text, fontWeight = FontWeight.ExtraBold, fontSize = 15.sp)
                                }
                                Text(RouteMessages.OFFLINE_DETAIL, color = ModoMision.Muted, fontSize = 13.sp)
                            }
                        }
                    }
                }
                detail.route is RouteOutcome.NoRoute -> {
                    Text(RouteMessages.NO_ROUTE, color = ModoMision.Red, fontWeight = FontWeight.Bold, fontSize = 16.sp)
                    detail.route.offline?.let { off ->
                        RouteFormat.restrictionsAt(off.restrictionsAt)?.let {
                            Text(it, color = ModoMision.Muted, fontSize = 13.sp)
                        }
                    }
                }
                detail.route is RouteOutcome.OutsideNetwork -> {
                    Text(RouteMessages.outsideNetwork(detail.route.point), color = ModoMision.Red, fontWeight = FontWeight.Bold)
                }
                detail.route is RouteOutcome.Error -> {
                    Text(detail.route.message, color = ModoMision.Red, fontWeight = FontWeight.SemiBold)
                }
            }
            OutlinedButton(
                onClick = onRecalculate,
                modifier = Modifier.fillMaxWidth().heightIn(min = if (handsFree) 64.dp else 52.dp),
                shape = RoundedCornerShape(corner),
                border = BorderStroke(2.dp, ModoMision.LineStrong),
            ) {
                Icon(Icons.Filled.Refresh, contentDescription = null, tint = ModoMision.Text)
                Text(" Recalcular ruta", color = ModoMision.Text, fontWeight = FontWeight.Bold)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ExecutionScreen(form: ExecutionFormUi, handsFree: Boolean, viewModel: CuadrillaViewModel) {
    val context = LocalContext.current
    var cameraOpen by rememberSaveable { mutableStateOf(false) }
    val corner = if (handsFree) 28.dp else 10.dp
    val cameraPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        cameraOpen = granted
    }
    val locationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (context.hasLocationPermission()) viewModel.captureGps()
    }

    if (cameraOpen) {
        BackHandler { cameraOpen = false }
        CameraCapture(
            onCaptured = { file -> cameraOpen = false; viewModel.onPhotoCaptured(file) },
            onCancel = { cameraOpen = false },
        )
        return
    }

    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text("Registrar ejecución") },
            navigationIcon = {
                IconButton(onClick = viewModel::backToDetail) {
                    Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver a la orden")
                }
            },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = ModoMision.Surface,
                titleContentColor = ModoMision.Text,
                navigationIconContentColor = ModoMision.Text,
            ),
        )
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(form.order.resumen(), color = ModoMision.Muted, fontWeight = FontWeight.Bold, fontSize = if (handsFree) 18.sp else 14.sp)
            Text(
                "Elegí el resultado",
                color = ModoMision.Text,
                fontSize = if (handsFree) 28.sp else 20.sp,
                fontWeight = FontWeight.ExtraBold,
            )

            ExecutionResult.entries.forEach { option ->
                val selected = form.resultado == option
                val (icon, borderColor, bgColor, fgColor) = resultStyle(option, selected)
                Surface(
                    color = bgColor,
                    shape = RoundedCornerShape(corner),
                    border = BorderStroke(if (selected) 3.dp else 2.dp, borderColor),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = if (handsFree) 112.dp else 72.dp)
                        .clickable(role = Role.RadioButton) { viewModel.selectResult(option) },
                ) {
                    Row(
                        Modifier.padding(14.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(14.dp),
                    ) {
                        Icon(icon, contentDescription = null, tint = fgColor, modifier = Modifier.size(if (handsFree) 44.dp else 28.dp))
                        Column(Modifier.weight(1f)) {
                            Text(option.label, color = fgColor, fontSize = if (handsFree) 26.sp else 18.sp, fontWeight = FontWeight.Black)
                            Text(option.subtitle, color = if (selected) fgColor else ModoMision.Muted, fontSize = if (handsFree) 15.sp else 13.sp)
                        }
                    }
                }
            }

            OutlinedTextField(
                value = form.observacion,
                onValueChange = viewModel::setObservation,
                label = { Text("Observación (opcional)") },
                supportingText = { Text("${form.observacion.length}/${CuadrillaMessages.MAX_OBSERVACION}") },
                minLines = 2,
                maxLines = 4,
                modifier = Modifier.fillMaxWidth(),
            )

            // GPS
            Surface(
                color = ModoMision.Surface,
                shape = RoundedCornerShape(corner),
                border = BorderStroke(2.dp, ModoMision.Line),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        form.gps?.let { String.format(Locale.ROOT, "GPS: %.5f, %.5f", it.lat, it.lon) } ?: "GPS sin capturar",
                        color = if (form.gps != null) ModoMision.Ok else ModoMision.Muted,
                        fontWeight = FontWeight.Bold,
                    )
                    form.gpsMessage?.let { Text(it, color = ModoMision.Red, fontSize = 13.sp) }
                    OutlinedButton(
                        onClick = {
                            if (context.hasLocationPermission()) viewModel.captureGps()
                            else locationPermission.launch(LOCATION_PERMISSIONS)
                        },
                        enabled = !form.locating,
                        modifier = Modifier.fillMaxWidth().heightIn(min = if (handsFree) 68.dp else 52.dp),
                        shape = RoundedCornerShape(corner),
                        border = BorderStroke(2.dp, ModoMision.LineStrong),
                    ) {
                        Icon(Icons.Filled.MyLocation, contentDescription = null, tint = ModoMision.Text)
                        Text(if (form.locating) " Buscando GPS…" else " Actualizar GPS", color = ModoMision.Text, fontWeight = FontWeight.Bold)
                    }
                }
            }

            // Foto (reutiliza CameraCapture + PhotoProcessor sin EXIF)
            Surface(
                color = ModoMision.Surface,
                shape = RoundedCornerShape(corner),
                border = BorderStroke(2.dp, ModoMision.Line),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (form.photoPath != null) {
                        PhotoPreview(form.photoPath)
                        OutlinedButton(
                            onClick = viewModel::removePhoto,
                            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                            shape = RoundedCornerShape(corner),
                        ) {
                            Text("Quitar foto", color = ModoMision.Red, fontWeight = FontWeight.Bold)
                        }
                    }
                    form.photoError?.let { Text(it, color = ModoMision.Red, fontSize = 13.sp) }
                    OutlinedButton(
                        onClick = { cameraPermission.launch(Manifest.permission.CAMERA) },
                        enabled = !form.processingPhoto,
                        modifier = Modifier.fillMaxWidth().heightIn(min = if (handsFree) 72.dp else 56.dp),
                        shape = RoundedCornerShape(corner),
                        border = BorderStroke(2.dp, ModoMision.LineStrong),
                    ) {
                        Icon(Icons.Filled.PhotoCamera, contentDescription = null, tint = ModoMision.Text)
                        Text(
                            when {
                                form.processingPhoto -> " Preparando foto…"
                                form.photoPath != null -> " Sacar otra foto"
                                else -> " Sacar foto de evidencia"
                            },
                            color = ModoMision.Text,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                }
            }

            form.error?.let { Text(it, color = ModoMision.Red, fontWeight = FontWeight.Bold) }

            Button(
                onClick = viewModel::submitExecution,
                enabled = form.canSubmit,
                modifier = Modifier.fillMaxWidth().heightIn(min = if (handsFree) 96.dp else 64.dp),
                shape = RoundedCornerShape(corner),
                colors = ButtonDefaults.buttonColors(containerColor = ModoMision.Accent, contentColor = ModoMision.OnAccent),
            ) {
                Text(
                    if (form.submitting) "Enviando…" else "Confirmar y enviar ejecución",
                    fontSize = if (handsFree) 24.sp else 18.sp,
                    fontWeight = FontWeight.Black,
                )
            }
            Spacer(Modifier.height(16.dp))
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun QueueScreen(ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val corner = if (ui.handsFree) 28.dp else 10.dp
    Column(Modifier.fillMaxSize()) {
        TopAppBar(
            title = { Text("Cola sin conexión") },
            navigationIcon = {
                IconButton(onClick = viewModel::backToOrders) {
                    Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Volver a mis órdenes")
                }
            },
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = ModoMision.Surface,
                titleContentColor = ModoMision.Text,
                navigationIconContentColor = ModoMision.Text,
            ),
        )
        LazyColumn(
            Modifier.fillMaxSize().padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            ui.message?.let { item { MissionBanner(it, isError = false, onDismiss = viewModel::dismissMessage) } }
            if (ui.unsent.isEmpty()) {
                item {
                    Text("No hay ejecuciones pendientes de envío.", color = ModoMision.Muted, fontSize = 16.sp)
                }
            } else {
                item {
                    Button(
                        onClick = viewModel::retryQueueNow,
                        enabled = !ui.retryingQueue,
                        modifier = Modifier.fillMaxWidth().heightIn(min = if (ui.handsFree) 72.dp else 56.dp),
                        shape = RoundedCornerShape(corner),
                        colors = ButtonDefaults.buttonColors(containerColor = ModoMision.Accent, contentColor = ModoMision.OnAccent),
                    ) {
                        Text(if (ui.retryingQueue) "Enviando…" else "Reintentar envío ahora", fontWeight = FontWeight.Black, fontSize = 18.sp)
                    }
                }
                items(ui.unsent.size, key = { ui.unsent[it].idempotencyKey }) { idx ->
                    val item = ui.unsent[idx]
                    QueueItemCard(item, corner, onDiscard = { viewModel.discardPending(item) })
                }
            }
        }
    }
}

@Composable
private fun QueueItemCard(item: PendingExecution, corner: androidx.compose.ui.unit.Dp, onDiscard: () -> Unit) {
    val rejected = item.estado == QueueState.REJECTED
    Surface(
        color = ModoMision.Surface,
        shape = RoundedCornerShape(corner),
        border = BorderStroke(2.dp, if (rejected) ModoMision.Red else ModoMision.Accent),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Text(item.ordenResumen, color = ModoMision.Text, fontWeight = FontWeight.ExtraBold, fontSize = 17.sp)
            Text(
                if (rejected) "Rechazada por el servidor" else "Guardada en el teléfono · se enviará una sola vez con señal",
                color = if (rejected) ModoMision.Red else ModoMision.Accent,
                fontWeight = FontWeight.Bold,
                fontSize = 14.sp,
            )
            Text("Resultado: ${item.resultado} · Clave: ${item.idempotencyKey.take(8)} · Intentos: ${item.intentos}", color = ModoMision.Muted, fontSize = 12.sp)
            item.ultimoError?.let { Text(it, color = ModoMision.Text, fontSize = 13.sp) }
            OutlinedButton(
                onClick = onDiscard,
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
                shape = RoundedCornerShape(8.dp),
            ) {
                Icon(Icons.Filled.Delete, contentDescription = null, tint = ModoMision.Red)
                Text(" Descartar", color = ModoMision.Red, fontWeight = FontWeight.Bold)
            }
        }
    }
}

@Composable
private fun PriorityBadge(prioridad: String, big: Boolean = false) {
    val (bg, fg) = when {
        prioridad.equals("Alta", ignoreCase = true) -> ModoMision.Red to ModoMision.OnRed
        prioridad.equals("Media", ignoreCase = true) -> ModoMision.Accent to ModoMision.OnAccent
        else -> ModoMision.Surface2 to ModoMision.Text
    }
    Surface(color = bg, shape = RoundedCornerShape(if (big) 14.dp else 4.dp)) {
        Text(
            prioridad.uppercase(Locale.ROOT),
            color = fg,
            fontSize = if (big) 14.sp else 12.sp,
            fontWeight = FontWeight.Black,
            modifier = Modifier.padding(horizontal = if (big) 12.dp else 8.dp, vertical = 4.dp),
        )
    }
}

@Composable
private fun MissionBanner(
    text: String,
    isError: Boolean,
    onDismiss: (() -> Unit)? = null,
    onRetry: (() -> Unit)? = null,
) {
    Surface(
        color = ModoMision.Surface2,
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(2.dp, if (isError) ModoMision.Red else ModoMision.Ok),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(text, color = ModoMision.Text, fontWeight = FontWeight.SemiBold)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                onRetry?.let { TextButton(onClick = it) { Text("Volver a intentar", color = ModoMision.Accent, fontWeight = FontWeight.Bold) } }
                onDismiss?.let { TextButton(onClick = it) { Text("Entendido", color = ModoMision.Accent, fontWeight = FontWeight.Bold) } }
            }
        }
    }
}

@Composable
private fun PhotoPreview(path: String) {
    val bitmap by produceState<ImageBitmap?>(null, path) {
        value = withContext(Dispatchers.IO) { BitmapFactory.decodeFile(path)?.asImageBitmap() }
    }
    bitmap?.let {
        Image(
            bitmap = it,
            contentDescription = "Foto de evidencia",
            contentScale = ContentScale.Crop,
            modifier = Modifier.fillMaxWidth().height(180.dp),
        )
    }
}

private data class ResultStyle(val icon: ImageVector, val border: Color, val bg: Color, val fg: Color)

private fun resultStyle(option: ExecutionResult, selected: Boolean): ResultStyle = when (option) {
    ExecutionResult.Resuelto -> ResultStyle(
        icon = Icons.Filled.CheckCircle,
        border = if (selected) ModoMision.Ok else ModoMision.LineStrong,
        bg = if (selected) ModoMision.Ok else ModoMision.Surface,
        fg = if (selected) ModoMision.OnOk else ModoMision.Text,
    )
    ExecutionResult.NoResuelto -> ResultStyle(
        icon = Icons.Filled.ErrorOutline,
        border = ModoMision.Red,
        bg = if (selected) ModoMision.Red else ModoMision.Surface,
        fg = if (selected) ModoMision.OnRed else ModoMision.Red,
    )
    ExecutionResult.Observado -> ResultStyle(
        icon = Icons.Filled.ReportProblem,
        border = if (selected) ModoMision.Accent else ModoMision.LineStrong,
        bg = if (selected) ModoMision.Accent else ModoMision.Surface,
        fg = if (selected) ModoMision.OnAccent else ModoMision.Text,
    )
}
