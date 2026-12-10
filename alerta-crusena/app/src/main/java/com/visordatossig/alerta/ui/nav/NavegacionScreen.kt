package com.visordatossig.alerta.ui.nav

import android.net.ConnectivityManager
import android.net.Network
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.Flag
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.ForkLeft
import androidx.compose.material.icons.filled.ForkRight
import androidx.compose.material.icons.filled.Merge
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material.icons.filled.Navigation
import androidx.compose.material.icons.filled.North
import androidx.compose.material.icons.filled.Place
import androidx.compose.material.icons.filled.RampLeft
import androidx.compose.material.icons.filled.RampRight
import androidx.compose.material.icons.filled.RoundaboutLeft
import androidx.compose.material.icons.filled.RoundaboutRight
import androidx.compose.material.icons.filled.Straight
import androidx.compose.material.icons.filled.TurnLeft
import androidx.compose.material.icons.filled.TurnRight
import androidx.compose.material.icons.filled.TurnSharpLeft
import androidx.compose.material.icons.filled.TurnSharpRight
import androidx.compose.material.icons.filled.TurnSlightLeft
import androidx.compose.material.icons.filled.TurnSlightRight
import androidx.compose.material.icons.filled.UTurnLeft
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.visordatossig.alerta.location.LOCATION_PERMISSIONS
import com.visordatossig.alerta.location.hasLocationPermission
import com.visordatossig.alerta.location.navigationFixes
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.FavoriteMarker
import com.visordatossig.alerta.map.MapCamera
import com.visordatossig.alerta.map.MapFocus
import com.visordatossig.alerta.map.MapOverlays
import com.visordatossig.alerta.map.VehicleMarker
import com.visordatossig.alerta.nav.CameraMode
import com.visordatossig.alerta.nav.Direction
import com.visordatossig.alerta.nav.Instructions
import com.visordatossig.alerta.nav.Maneuver
import com.visordatossig.alerta.nav.ManeuverType
import com.visordatossig.alerta.nav.NavCamera
import com.visordatossig.alerta.route.Place
import com.visordatossig.alerta.ui.components.MonoStyle
import com.visordatossig.alerta.ui.components.rememberReducedMotion
import com.visordatossig.alerta.ui.modes.NavUi
import com.visordatossig.alerta.ui.modes.NavegacionViewModel
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import kotlinx.coroutines.delay

/** Textos propios de la pantalla de viaje (voseo). */
object NavCopy {
    const val END = "Terminar viaje"
    const val RECENTER = "Recentrar"
    const val MUTE = "Silenciar la voz"
    const val UNMUTE = "Activar la voz"
    const val LOCATION_TITLE = "Necesitamos tu ubicación precisa"
    const val LOCATION_BODY =
        "Para guiarte paso a paso, la app sigue tu auto en el mapa y pide la ruta desde donde estás. Usa la ubicación solo mientras dure el viaje."
    const val LOCATION_BUTTON = "Dar permiso de ubicación"
    const val BACK_HINT = "Para salir de la navegación, tocá «Terminar viaje»."
    const val NO_VOICE = "Este teléfono no tiene voz en español: seguí las indicaciones de la pantalla."
    fun goTo(nombre: String) = "¿Ir a $nombre?"
}

/**
 * Viaje en auto (S26): mapa siguiendo al vehículo («Centrado en navegación» rumbo arriba e inclinado, o «Fijo al norte»),
 * cartel grande con la próxima maniobra, hora de llegada, calle actual, avisos de incidentes confirmados en la ruta,
 * voz con TextToSpeech y pantalla siempre encendida. Sin formularios: todo se maneja con botones de 56 dp o más.
 */
@Composable
fun NavegacionScreen(
    mapStyleUrl: String,
    favorites: List<FavoriteMarker>,
    viewModel: NavegacionViewModel,
    onFinish: () -> Unit,
) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    val reducedMotion = rememberReducedMotion()
    var permitted by remember { mutableStateOf(context.hasLocationPermission()) }
    val permissionLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        permitted = context.hasLocationPermission()
    }
    var hint by remember { mutableStateOf<String?>(null) }
    var pendingFavorite by remember { mutableStateOf<FavoriteMarker?>(null) }

    // Pantalla encendida mientras dure el viaje.
    val view = LocalView.current
    DisposableEffect(view) {
        view.keepScreenOn = true
        onDispose { view.keepScreenOn = false }
    }

    // Voz: TextToSpeech en español con foco de audio; en silencio se corta lo que se está diciendo.
    val speaker = remember { NavSpeaker(context) { hint = NavCopy.NO_VOICE } }
    DisposableEffect(speaker) { onDispose { speaker.shutdown() } }
    LaunchedEffect(speaker) { viewModel.speech.collect(speaker::speak) }
    LaunchedEffect(ui.muted) { if (ui.muted) speaker.stop() }

    // GPS solo con la app a la vista (no hay servicio en segundo plano).
    LaunchedEffect(permitted, lifecycleOwner) {
        if (!permitted) return@LaunchedEffect
        lifecycleOwner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            context.navigationFixes().collect(viewModel::onLocation)
        }
    }

    // Al volver a la app: chequeo en vivo; también cuando vuelve la red.
    val currentVm by rememberUpdatedState(viewModel)
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event -> if (event == Lifecycle.Event.ON_RESUME) currentVm.onResume() }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }
    DisposableEffect(context) {
        val connectivity = context.getSystemService(ConnectivityManager::class.java)
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) = currentVm.onNetworkAvailable()
            override fun onLost(network: Network) = currentVm.onNetworkLost()
        }
        val registered = runCatching { connectivity?.registerDefaultNetworkCallback(callback) }.isSuccess
        onDispose { if (registered) runCatching { connectivity?.unregisterNetworkCallback(callback) } }
    }

    BackHandler { hint = NavCopy.BACK_HINT }
    LaunchedEffect(hint) { if (hint != null) { delay(4_000); hint = null } }
    LaunchedEffect(ui.notice) { if (ui.notice != null && !ui.rerouting) { delay(8_000); viewModel.dismissNotice() } }

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val density = LocalDensity.current
        // Rumbo arriba: el vehículo va en el tercio inferior para ver más calle por delante.
        val bottomPaddingPx = with(density) { (maxHeight * 0.38f).toPx().toDouble() }
        val position = ui.position ?: ui.route.firstOrNull()
        var focus by remember { mutableStateOf<MapFocus?>(null) }
        LaunchedEffect(position, ui.courseDeg, ui.speedMps, ui.camera, reducedMotion) {
            val p = position ?: return@LaunchedEffect
            val target = NavCamera.target(ui.camera, p, ui.courseDeg, ui.speedMps) ?: return@LaunchedEffect
            focus = MapFocus.Follow(
                center = target.center,
                bearing = target.bearing,
                tilt = target.tilt,
                zoom = target.zoom,
                animate = !reducedMotion,
                bottomPaddingPx = if (ui.camera.mode == CameraMode.HeadingUp) bottomPaddingPx else 0.0,
            )
        }
        AlertaMap(
            styleUrl = mapStyleUrl,
            modifier = Modifier.fillMaxSize(),
            attributionPadding = Modifier.padding(bottom = 190.dp),
            initialCamera = position?.let { MapCamera(it, 17.0) },
            overlays = MapOverlays(
                incidents = ui.incidentsNearby,
                route = ui.route,
                favorites = favorites,
                vehicle = ui.position?.let { VehicleMarker(it, ui.courseDeg ?: 0.0) },
            ),
            focus = focus,
            onUserGesture = viewModel::onUserPan,
            onFavoriteClick = { pendingFavorite = it },
        )

        Column(
            Modifier.align(Alignment.TopCenter).fillMaxWidth().statusBarsPadding().padding(horizontal = 10.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            ManeuverBanner(ui)
            if (ui.offline) DriveAlert(Instructions.OFFLINE, Icons.Filled.CloudOff, danger = false)
            if (ui.withoutIncidentCoverage) DriveAlert(ui.coverageWarning ?: Instructions.NO_COVERAGE, Icons.Filled.Info, danger = false)
            ui.incidentAlert?.let { DriveAlert(it, Icons.Filled.Warning, danger = true) }
            ui.notice?.let { DriveAlert(it, Icons.Filled.Navigation, danger = false) }
            hint?.let { DriveAlert(it, null, danger = false) }
        }

        Column(
            Modifier.align(Alignment.CenterEnd).padding(end = 10.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            val mode = ui.camera.mode
            RoundControl(
                icon = if (mode == CameraMode.HeadingUp) Icons.Filled.Navigation else Icons.Filled.North,
                label = "Cámara: ${mode.label}. Tocá para cambiar a ${if (mode == CameraMode.HeadingUp) CameraMode.NorthUp.label else CameraMode.HeadingUp.label}",
                onClick = viewModel::toggleCamera,
            )
            RoundControl(
                icon = if (ui.muted) Icons.AutoMirrored.Filled.VolumeOff else Icons.AutoMirrored.Filled.VolumeUp,
                label = if (ui.muted) NavCopy.UNMUTE else NavCopy.MUTE,
                onClick = viewModel::toggleMute,
            )
            if (ui.camera.showRecenter) RoundControl(Icons.Filled.MyLocation, NavCopy.RECENTER, viewModel::recenter, highlighted = true)
        }

        TripPanel(ui, onFinish = onFinish, modifier = Modifier.align(Alignment.BottomCenter))

        pendingFavorite?.let { fav ->
            FavoriteConfirm(
                fav,
                onGo = {
                    pendingFavorite = null
                    viewModel.changeDestination(Place(fav.id, fav.nombre, fav.point.lat, fav.point.lon))
                },
                onCancel = { pendingFavorite = null },
                modifier = Modifier.align(Alignment.Center),
            )
        }

        if (!permitted) {
            LocationRationale(
                onGrant = { permissionLauncher.launch(LOCATION_PERMISSIONS) },
                onFinish = onFinish,
                modifier = Modifier.align(Alignment.Center),
            )
        }
    }
}

/** Cartel de la próxima maniobra: ícono, distancia enorme, indicación y la siguiente. */
@Composable
private fun ManeuverBanner(ui: NavUi) {
    val scheme = MaterialTheme.colorScheme
    val shape = RoundedCornerShape(20.dp)
    Column(
        Modifier
            .fillMaxWidth()
            .clip(shape)
            .background(scheme.primary)
            .semantics(mergeDescendants = true) { liveRegion = LiveRegionMode.Polite },
    ) {
        Row(Modifier.padding(horizontal = 16.dp, vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(
                if (ui.arrived) Icons.Filled.Flag else maneuverIcon(ui.maneuver),
                contentDescription = null,
                tint = scheme.onPrimary,
                modifier = Modifier.size(64.dp),
            )
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                ui.distanceToNext?.takeIf { !ui.arrived }?.let {
                    Text(it, color = scheme.onPrimary, fontSize = 40.sp, lineHeight = 44.sp, fontWeight = FontWeight.Black, style = MonoStyle)
                }
                Text(
                    ui.instruction ?: if (ui.rerouting) Instructions.REROUTE else "Seguí la ruta",
                    color = scheme.onPrimary,
                    fontSize = 24.sp,
                    lineHeight = 28.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 3,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.semantics { heading() },
                )
            }
        }
        ui.thenText?.takeIf { !ui.arrived }?.let { then ->
            Text(
                then,
                color = scheme.onPrimary,
                fontSize = 18.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.fillMaxWidth().background(Color.Black.copy(alpha = 0.18f)).padding(horizontal = 16.dp, vertical = 8.dp),
            )
        }
    }
}

/** Aviso en vivo debajo del cartel (incidente confirmado, sin conexión, recalculando). */
@Composable
private fun DriveAlert(text: String, icon: ImageVector?, danger: Boolean) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val bg = if (danger) colors.peligroSuave else colors.panel
    val fg = if (danger) colors.onPeligroSuave else scheme.onSurface
    val border = if (danger) scheme.error else colors.panelBorde
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(16.dp))
            .background(bg)
            .border(2.dp, border, RoundedCornerShape(16.dp))
            .padding(horizontal = 14.dp, vertical = 12.dp)
            .semantics(mergeDescendants = true) { liveRegion = LiveRegionMode.Assertive },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        icon?.let {
            Icon(it, contentDescription = null, tint = if (danger) scheme.error else scheme.primary, modifier = Modifier.size(28.dp))
            Spacer(Modifier.width(10.dp))
        }
        Text(text, color = fg, fontSize = 19.sp, lineHeight = 23.sp, fontWeight = FontWeight.Bold)
    }
}

@Composable
private fun RoundControl(icon: ImageVector, label: String, onClick: () -> Unit, highlighted: Boolean = false) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = CircleShape,
        color = if (highlighted) scheme.primary else colors.panel,
        contentColor = if (highlighted) scheme.onPrimary else scheme.onSurface,
        border = androidx.compose.foundation.BorderStroke(1.dp, colors.panelBorde),
        shadowElevation = if (colors.oscuro) 0.dp else 4.dp,
        modifier = Modifier.size(64.dp).semantics { contentDescription = label },
    ) {
        Box(contentAlignment = Alignment.Center) { Icon(icon, contentDescription = null, modifier = Modifier.size(32.dp)) }
    }
}

/** Panel inferior: hora de llegada, tiempo y distancia que faltan, calle actual y «Terminar viaje». */
@Composable
private fun TripPanel(ui: NavUi, onFinish: () -> Unit, modifier: Modifier = Modifier) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)
    Column(
        modifier
            .fillMaxWidth()
            .clip(shape)
            .background(colors.panel)
            .border(1.dp, colors.panelBorde, shape)
            .navigationBarsPadding()
            .padding(horizontal = 18.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (ui.arrived) {
            Text(Instructions.ARRIVED, fontSize = 30.sp, fontWeight = FontWeight.Black, modifier = Modifier.semantics { heading() })
            ui.destination?.label?.let { Text(it, fontSize = 18.sp, color = scheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis) }
        } else {
            Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                ui.eta?.let {
                    Column {
                        Text("Llegada", fontSize = 14.sp, color = scheme.onSurfaceVariant, fontWeight = FontWeight.SemiBold)
                        Text(it, fontSize = 34.sp, lineHeight = 36.sp, fontWeight = FontWeight.Black, style = MonoStyle)
                    }
                }
                Column(Modifier.weight(1f)) {
                    Text(
                        listOfNotNull(ui.remainingTime, ui.remainingDistance).joinToString(" · "),
                        fontSize = 22.sp,
                        fontWeight = FontWeight.Bold,
                        color = scheme.primary,
                    )
                    ui.street?.let { Text("Por $it", fontSize = 17.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
            ui.destination?.label?.let {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Place, contentDescription = null, tint = scheme.onSurfaceVariant, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(it, fontSize = 15.sp, color = scheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        Button(
            onClick = onFinish,
            modifier = Modifier.fillMaxWidth().heightIn(min = 60.dp),
            shape = RoundedCornerShape(16.dp),
            colors = ButtonDefaults.buttonColors(containerColor = scheme.error, contentColor = scheme.onError),
        ) { Text(NavCopy.END, fontSize = 20.sp, fontWeight = FontWeight.Bold) }
    }
}

@Composable
private fun FavoriteConfirm(fav: FavoriteMarker, onGo: () -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier) {
    val colors = LocalAlertaColors.current
    Surface(modifier.padding(24.dp), shape = RoundedCornerShape(20.dp), color = colors.panel, border = androidx.compose.foundation.BorderStroke(1.dp, colors.panelBorde)) {
        Column(Modifier.padding(18.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(NavCopy.goTo(fav.nombre), fontSize = 22.sp, fontWeight = FontWeight.Bold)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedButton(onClick = onCancel, modifier = Modifier.weight(1f).heightIn(min = 56.dp)) { Text("No", fontSize = 18.sp) }
                Button(onClick = onGo, modifier = Modifier.weight(1f).heightIn(min = 56.dp)) { Text("Ir", fontSize = 18.sp, fontWeight = FontWeight.Bold) }
            }
        }
    }
}

@Composable
private fun LocationRationale(onGrant: () -> Unit, onFinish: () -> Unit, modifier: Modifier = Modifier) {
    val colors = LocalAlertaColors.current
    Surface(modifier.padding(20.dp), shape = RoundedCornerShape(20.dp), color = colors.panel, border = androidx.compose.foundation.BorderStroke(1.dp, colors.panelBorde)) {
        Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(NavCopy.LOCATION_TITLE, fontSize = 22.sp, fontWeight = FontWeight.Bold, modifier = Modifier.semantics { heading() })
            Text(NavCopy.LOCATION_BODY, fontSize = 17.sp)
            Button(onClick = onGrant, modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp)) { Text(NavCopy.LOCATION_BUTTON, fontSize = 18.sp, fontWeight = FontWeight.Bold) }
            OutlinedButton(onClick = onFinish, modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp)) { Text(NavCopy.END, fontSize = 18.sp) }
        }
    }
}

/** Ícono de Material para la maniobra (hacia el lado de la salida o del giro). */
private fun maneuverIcon(m: Maneuver?): ImageVector {
    if (m == null) return Icons.Filled.Straight
    val d = m.direction
    val left = d == Direction.Left || d == Direction.SlightLeft || d == Direction.SharpLeft
    return when (m.type) {
        ManeuverType.Arrive -> Icons.Filled.Flag
        ManeuverType.Roundabout, ManeuverType.ExitRoundabout -> if (left) Icons.Filled.RoundaboutLeft else Icons.Filled.RoundaboutRight
        ManeuverType.Fork -> if (left) Icons.Filled.ForkLeft else Icons.Filled.ForkRight
        ManeuverType.Merge -> Icons.Filled.Merge
        ManeuverType.OnRamp, ManeuverType.OffRamp -> if (left) Icons.Filled.RampLeft else Icons.Filled.RampRight
        else -> when (d) {
            Direction.Left -> Icons.Filled.TurnLeft
            Direction.Right -> Icons.Filled.TurnRight
            Direction.SlightLeft -> Icons.Filled.TurnSlightLeft
            Direction.SlightRight -> Icons.Filled.TurnSlightRight
            Direction.SharpLeft -> Icons.Filled.TurnSharpLeft
            Direction.SharpRight -> Icons.Filled.TurnSharpRight
            Direction.UTurn -> Icons.Filled.UTurnLeft
            Direction.Straight, null -> Icons.Filled.Straight
        }
    }
}
