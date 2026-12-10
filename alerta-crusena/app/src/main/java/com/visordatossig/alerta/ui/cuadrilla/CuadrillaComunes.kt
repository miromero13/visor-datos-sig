package com.visordatossig.alerta.ui.cuadrilla

import android.graphics.BitmapFactory
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.view.HapticFeedbackConstants
import android.view.View
import android.view.accessibility.AccessibilityManager
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.detectTapGestures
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.CloudUpload
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.ReportProblem
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.disabled
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.ModoCuadrilla
import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.route.RouteFormat
import com.visordatossig.alerta.route.RouteMessages
import com.visordatossig.alerta.route.RouteOutcome
import com.visordatossig.alerta.ui.theme.BotonTema
import com.visordatossig.alerta.ui.theme.LocalAlertaColors
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.Locale

// ---------------------------------------------------------------------------------------------------------------
// Medidas del sistema compartido: el 02 usa píldoras y hojas de radio 24; el 03, radio único 28 y objetivos ≥ 56 dp.
// ---------------------------------------------------------------------------------------------------------------

internal object Medidas {
    val Pildora: Shape = RoundedCornerShape(50)
    val Hoja: Shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)
    val Ficha: Shape = RoundedCornerShape(18.dp)
    val Grande: Shape = RoundedCornerShape(28.dp)
    val BotonTurno: Dp = 56.dp
    val BotonGrande: Dp = 72.dp
    val BotonEnorme: Dp = 120.dp
}

/** Textos y datos de una orden que comparten los dos modos. */
internal fun OrdenCuadrilla.titulo(): String = incidente?.tipo?.takeIf { it.isNotBlank() } ?: "Orden $tipo"

internal fun OrdenCuadrilla.lugar(): String? =
    indicaciones?.takeIf { it.isNotBlank() } ?: incidente?.descripcion?.takeIf { it.isNotBlank() }

internal fun OrdenCuadrilla.codigo(): String? = incidente?.codigoSeguimiento?.takeIf { it.isNotBlank() }

internal fun etiquetaResultado(apiValue: String?): String? =
    apiValue?.let { v -> ExecutionResult.entries.firstOrNull { it.apiValue == v }?.label ?: v }

/** Las órdenes propias como puntos del mapa (mismo color por categoría que el mapa ciudadano). */
internal fun ordenesEnMapa(ordenes: List<OrdenCuadrilla>): List<PublicIncident> = ordenes.mapNotNull { o ->
    o.incidente?.let {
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
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Vibración y movimiento
// ---------------------------------------------------------------------------------------------------------------

/**
 * Respuesta háptica de las acciones clave. Usa la vibración háptica de la vista (sin permiso VIBRATE) y respeta el
 * ajuste de vibración al tocar del teléfono.
 */
internal class Hapticos(private val view: View) {
    fun confirmar() {
        view.performHapticFeedback(if (Build.VERSION.SDK_INT >= 30) HapticFeedbackConstants.CONFIRM else HapticFeedbackConstants.LONG_PRESS)
    }

    fun rechazo() {
        view.performHapticFeedback(if (Build.VERSION.SDK_INT >= 30) HapticFeedbackConstants.REJECT else HapticFeedbackConstants.LONG_PRESS)
    }

    fun toque() {
        view.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
    }
}

@Composable
internal fun rememberHapticos(): Hapticos {
    val view = LocalView.current
    return remember(view) { Hapticos(view) }
}

/** True si el teléfono tiene las animaciones desactivadas (ajuste de accesibilidad «Quitar animaciones»). */
@Composable
internal fun movimientoReducido(): Boolean {
    val context = LocalContext.current
    return remember(context) {
        Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
    }
}

@Composable
private fun lectorDePantallaActivo(): Boolean {
    val context = LocalContext.current
    return remember(context) {
        context.getSystemService(AccessibilityManager::class.java)?.isTouchExplorationEnabled == true
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Barras, selector de modo, chips y avisos
// ---------------------------------------------------------------------------------------------------------------

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CuadrillaBarra(titulo: String, volver: String, onVolver: () -> Unit, grande: Boolean) {
    TopAppBar(
        title = {
            Text(
                titulo,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                fontWeight = FontWeight.ExtraBold,
                fontSize = if (grande) 22.sp else 19.sp,
                modifier = Modifier.semantics { heading() },
            )
        },
        navigationIcon = {
            IconButton(onClick = onVolver, modifier = Modifier.size(if (grande) 64.dp else 48.dp)) {
                Icon(
                    Icons.AutoMirrored.Filled.ArrowBack,
                    contentDescription = volver,
                    modifier = Modifier.size(if (grande) 32.dp else 24.dp),
                )
            }
        },
        actions = { BotonTema(Modifier.size(if (grande) 64.dp else 48.dp)) },
        colors = TopAppBarDefaults.topAppBarColors(
            containerColor = MaterialTheme.colorScheme.background,
            titleContentColor = MaterialTheme.colorScheme.onBackground,
            navigationIconContentColor = MaterialTheme.colorScheme.onBackground,
            actionIconContentColor = MaterialTheme.colorScheme.onBackground,
        ),
    )
}

/** «Turno en una pantalla» | «Manos libres»: la elección se guarda en el teléfono. */
@Composable
internal fun SelectorModo(modo: ModoCuadrilla, onModo: (ModoCuadrilla) -> Unit, grande: Boolean, modifier: Modifier = Modifier) {
    val cs = MaterialTheme.colorScheme
    SingleChoiceSegmentedButtonRow(modifier.fillMaxWidth().semantics { contentDescription = "Modo de trabajo" }) {
        ModoCuadrilla.entries.forEachIndexed { index, m ->
            SegmentedButton(
                selected = m == modo,
                onClick = { onModo(m) },
                shape = SegmentedButtonDefaults.itemShape(index, ModoCuadrilla.entries.size),
                modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp),
                colors = SegmentedButtonDefaults.colors(
                    activeContainerColor = cs.primary,
                    activeContentColor = cs.onPrimary,
                    activeBorderColor = cs.primary,
                    inactiveContainerColor = cs.surface,
                    inactiveContentColor = cs.onSurface,
                    inactiveBorderColor = cs.outline,
                ),
                label = {
                    Text(
                        m.etiqueta,
                        fontWeight = FontWeight.Bold,
                        fontSize = if (grande) 17.sp else 14.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                },
            )
        }
    }
}

@Composable
internal fun PrioridadChip(prioridad: String, grande: Boolean = false) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val (bg, fg, borde) = when (prioridad.lowercase(Locale.ROOT)) {
        "alta" -> Triple(cs.error, cs.onError, null)
        "media" -> Triple(c.aviso, c.onAviso, c.avisoBorde)
        else -> Triple(cs.surfaceContainerHigh, cs.onSurface, cs.outlineVariant)
    }
    Surface(color = bg, contentColor = fg, shape = Medidas.Pildora, border = borde?.let { BorderStroke(1.dp, it) }) {
        Text(
            if (grande) "PRIORIDAD ${prioridad.uppercase(Locale.ROOT)}" else prioridad.uppercase(Locale.ROOT),
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Black,
            fontSize = if (grande) 16.sp else 11.sp,
            modifier = Modifier.padding(horizontal = if (grande) 14.dp else 8.dp, vertical = if (grande) 6.dp else 3.dp),
        )
    }
}

/** Número de la orden en el turno (círculo del 02). */
@Composable
internal fun NumeroOrden(n: Int, activo: Boolean, tamano: Dp = 28.dp) {
    val cs = MaterialTheme.colorScheme
    Box(
        Modifier.size(tamano).background(if (activo) cs.primary else cs.onSurface, CircleShape),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            "$n",
            color = if (activo) cs.onPrimary else cs.surface,
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.ExtraBold,
            fontSize = (tamano.value * 0.46f).sp,
        )
    }
}

enum class TipoAviso { Info, Error, Quitada, SinConexion }

/** Tarjeta de aviso (`.note-card` del 02): info, error, orden quitada o sin conexión. */
@Composable
internal fun Aviso(
    tipo: TipoAviso,
    titulo: String,
    texto: String?,
    grande: Boolean,
    modifier: Modifier = Modifier,
    accion: String? = null,
    onAccion: (() -> Unit)? = null,
    onCerrar: (() -> Unit)? = null,
) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val (bg, fg, borde) = when (tipo) {
        TipoAviso.Info -> Triple(c.acentoSuave, cs.onSurface, cs.primary)
        TipoAviso.Error -> Triple(cs.errorContainer, cs.onErrorContainer, cs.error)
        TipoAviso.Quitada -> Triple(c.aviso, c.onAviso, c.avisoBorde)
        TipoAviso.SinConexion -> Triple(cs.surfaceContainerHigh, cs.onSurface, cs.outline)
    }
    val icono = when (tipo) {
        TipoAviso.Info -> Icons.Filled.CheckCircle
        TipoAviso.Error -> Icons.Filled.ErrorOutline
        TipoAviso.Quitada -> Icons.Filled.ReportProblem
        TipoAviso.SinConexion -> Icons.Filled.CloudOff
    }
    Surface(
        color = bg,
        contentColor = fg,
        shape = if (grande) Medidas.Grande else Medidas.Ficha,
        border = BorderStroke(if (grande) 3.dp else 1.5.dp, borde),
        modifier = modifier.fillMaxWidth().semantics { liveRegion = if (tipo == TipoAviso.Error || tipo == TipoAviso.Quitada) LiveRegionMode.Assertive else LiveRegionMode.Polite },
    ) {
        Column(Modifier.padding(if (grande) 18.dp else 14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Icon(icono, contentDescription = null, tint = borde, modifier = Modifier.size(if (grande) 32.dp else 22.dp))
                Text(titulo, fontWeight = FontWeight.ExtraBold, fontSize = if (grande) 20.sp else 15.sp)
            }
            texto?.takeIf { it.isNotBlank() }?.let { Text(it, fontSize = if (grande) 17.sp else 14.sp, lineHeight = if (grande) 23.sp else 19.sp) }
            if (accion != null || onCerrar != null) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (accion != null && onAccion != null) {
                        TextButton(onClick = onAccion, modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp)) {
                            Text(accion, color = fg, fontWeight = FontWeight.ExtraBold, fontSize = if (grande) 18.sp else 15.sp)
                        }
                    }
                    if (onCerrar != null) {
                        TextButton(onClick = onCerrar, modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp)) {
                            Text("Entendido", color = fg, fontWeight = FontWeight.ExtraBold, fontSize = if (grande) 18.sp else 15.sp)
                        }
                    }
                }
            }
        }
    }
}

/** Mensaje de la pantalla de órdenes: confirmación, orden quitada (reasignada, cancelada o cerrada) o guardado. */
@Composable
internal fun AvisoMensaje(ui: CuadrillaUi, grande: Boolean, onCerrar: () -> Unit) {
    val msg = ui.message ?: return
    if (ui.ordenQuitada) {
        Aviso(TipoAviso.Quitada, "Orden quitada de tu lista", "$msg Puede haber sido reasignada, cancelada o cerrada.", grande, onCerrar = onCerrar)
    } else {
        Aviso(TipoAviso.Info, "Listo", msg, grande, onCerrar = onCerrar)
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Resultado de la ejecución
// ---------------------------------------------------------------------------------------------------------------

internal data class EstiloResultado(val icono: ImageVector, val color: Color, val onColor: Color)

/** Ícono y color de cada resultado, tomados del tema (se distinguen también por ícono y texto, no solo por color). */
@Composable
internal fun estiloResultado(option: ExecutionResult): EstiloResultado {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    return when (option) {
        ExecutionResult.Resuelto -> EstiloResultado(Icons.Filled.CheckCircle, c.exito, c.onExito)
        ExecutionResult.NoResuelto -> EstiloResultado(Icons.Filled.ErrorOutline, cs.error, cs.onError)
        ExecutionResult.Observado -> EstiloResultado(Icons.Filled.Visibility, cs.onSurface, cs.surface)
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Mantener para cerrar
// ---------------------------------------------------------------------------------------------------------------

/**
 * Anillo «Mantener para cerrar» (02, pantalla 4): se mantiene pulsado 1,2 s (o Espacio/Enter con teclado); si se
 * suelta antes, no pasa nada. Con TalkBack se muestra un botón común, y el anillo también acepta la acción de clic de
 * accesibilidad.
 */
@Composable
internal fun MantenerParaCerrarBoton(
    habilitado: Boolean,
    enviando: Boolean,
    onConfirmar: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val cs = MaterialTheme.colorScheme
    val hapticos = rememberHapticos()
    val confirmar by rememberUpdatedState(onConfirmar)
    val activo = habilitado && !enviando

    if (lectorDePantallaActivo()) {
        Button(
            onClick = { hapticos.confirmar(); confirmar() },
            enabled = activo,
            shape = Medidas.Pildora,
            modifier = modifier.fillMaxWidth().heightIn(min = Medidas.BotonTurno),
        ) {
            Text(if (enviando) "Enviando…" else "Cerrar la orden", fontSize = 17.sp, fontWeight = FontWeight.ExtraBold)
        }
        return
    }

    var estado by remember { mutableStateOf(MantenerParaCerrar()) }
    var ahora by remember { mutableLongStateOf(0L) }
    val activoActual by rememberUpdatedState(activo)

    LaunchedEffect(estado.manteniendo) {
        while (estado.manteniendo) {
            withFrameMillis { }
            ahora = SystemClock.uptimeMillis()
            estado = estado.actualizar(ahora)
        }
    }
    LaunchedEffect(estado.confirmado) {
        if (estado.confirmado) {
            hapticos.confirmar()
            confirmar()
        }
    }
    // Si el envío terminó con error, el anillo vuelve a estar disponible.
    LaunchedEffect(enviando) {
        if (!enviando && estado.confirmado) estado = MantenerParaCerrar()
    }

    val progreso = estado.avance(ahora)
    val pista = cs.surfaceContainerHigh
    val relleno = cs.primary
    Column(modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Box(
            Modifier
                .size(150.dp)
                .clearAndSetSemantics {
                    role = Role.Button
                    contentDescription = if (activo) "Mantener para cerrar la orden" else "Cerrar la orden: completá lo que falta primero"
                    stateDescription = if (enviando) "Enviando" else "${(progreso * 100).toInt()} %"
                    if (!activo) disabled()
                    onClick(label = "Cerrar la orden") {
                        if (activoActual) {
                            hapticos.confirmar()
                            confirmar()
                        }
                        activoActual
                    }
                }
                .focusable(enabled = activo)
                .onKeyEvent { e ->
                    if (e.key != Key.Spacebar && e.key != Key.Enter && e.key != Key.NumPadEnter) return@onKeyEvent false
                    val t = SystemClock.uptimeMillis()
                    when (e.type) {
                        KeyEventType.KeyDown -> if (!estado.manteniendo) {
                            ahora = t
                            estado = estado.presionar(t, activoActual)
                        }
                        KeyEventType.KeyUp -> {
                            ahora = t
                            estado = estado.soltar(t)
                        }
                    }
                    true
                }
                .pointerInput(Unit) {
                    detectTapGestures(onPress = {
                        val t0 = SystemClock.uptimeMillis()
                        ahora = t0
                        estado = estado.presionar(t0, activoActual)
                        if (estado.manteniendo) hapticos.toque()
                        tryAwaitRelease()
                        val t1 = SystemClock.uptimeMillis()
                        ahora = t1
                        estado = estado.soltar(t1)
                    })
                },
            contentAlignment = Alignment.Center,
        ) {
            Canvas(Modifier.fillMaxSize()) {
                val ancho = 13.dp.toPx()
                val radio = size.minDimension / 2 - ancho / 2
                val esquina = Offset(center.x - radio, center.y - radio)
                drawArc(pista, 0f, 360f, false, esquina, Size(radio * 2, radio * 2), style = Stroke(ancho))
                drawArc(relleno, -90f, 360f * progreso, false, esquina, Size(radio * 2, radio * 2), style = Stroke(ancho))
            }
            Box(
                Modifier.size(124.dp).background(if (activo) cs.primary else cs.surfaceContainerHigh, CircleShape),
                contentAlignment = Alignment.Center,
            ) {
                val fg = if (activo) cs.onPrimary else cs.onSurfaceVariant
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    when {
                        enviando -> CircularProgressIndicator(Modifier.size(30.dp), color = fg, strokeWidth = 3.dp)
                        activo -> Icon(Icons.Filled.CheckCircle, contentDescription = null, tint = fg, modifier = Modifier.size(30.dp))
                        else -> Icon(Icons.Filled.Lock, contentDescription = null, tint = fg, modifier = Modifier.size(30.dp))
                    }
                    Text(
                        when {
                            enviando -> "Enviando…"
                            activo -> "Mantener\npara cerrar"
                            else -> "Completá\nprimero"
                        },
                        color = fg,
                        textAlign = TextAlign.Center,
                        fontWeight = FontWeight.ExtraBold,
                        fontSize = 15.sp,
                        lineHeight = 18.sp,
                    )
                }
            }
        }
        Text(
            if (activo) "Mantené pulsado 1,2 s. Si soltás antes, no pasa nada." else "Completá lo que falta para poder cerrar.",
            color = cs.onSurfaceVariant,
            fontSize = 14.sp,
            textAlign = TextAlign.Center,
        )
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Ruta segura
// ---------------------------------------------------------------------------------------------------------------

/** Ruta segura en línea o sin conexión (V39, con la hora de la copia de restricciones). */
@Composable
internal fun TarjetaRuta(detail: OrderDetailUi, grande: Boolean, onRecalcular: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    Surface(
        color = cs.surfaceContainerLow,
        shape = if (grande) Medidas.Grande else Medidas.Ficha,
        border = BorderStroke(if (grande) 3.dp else 1.5.dp, if (grande) cs.outline else cs.outlineVariant),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            Modifier.padding(if (grande) 18.dp else 14.dp).semantics(mergeDescendants = false) { liveRegion = LiveRegionMode.Polite },
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text("Ruta segura", color = cs.onSurfaceVariant, fontWeight = FontWeight.Bold, fontSize = if (grande) 16.sp else 13.sp)
            when {
                detail.routing -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    CircularProgressIndicator(Modifier.size(if (grande) 32.dp else 22.dp), color = cs.primary, strokeWidth = 3.dp)
                    Text("Calculando ruta segura…", fontWeight = FontWeight.Bold, fontSize = if (grande) 20.sp else 15.sp)
                }
                detail.routeMessage != null -> Text(detail.routeMessage, color = cs.error, fontWeight = FontWeight.SemiBold, fontSize = if (grande) 18.sp else 14.sp)
                detail.route is RouteOutcome.Found -> {
                    val found = detail.route
                    RouteFormat.summary(found.distanceM, found.durationS)?.let {
                        Text(it, fontSize = if (grande) 40.sp else 22.sp, lineHeight = if (grande) 44.sp else 26.sp, fontWeight = FontWeight.Black)
                    }
                    Text(RouteFormat.motor(found.motor, found.withoutIncidentCoverage, found.partialCoverage), color = cs.onSurfaceVariant, fontSize = if (grande) 16.sp else 13.sp)
                    if (found.withoutIncidentCoverage) {
                        Surface(color = c.aviso, shape = RoundedCornerShape(12.dp), border = BorderStroke(2.dp, c.avisoBorde)) {
                            Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Text(if (found.partialCoverage) RouteMessages.PARTIAL_COVERAGE_BADGE else RouteMessages.NO_COVERAGE_BADGE, color = c.onAviso, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                                Text(found.coverageWarning ?: RouteMessages.outsideCoverage(null), color = c.onAviso, fontSize = 13.sp)
                            }
                        }
                    }
                    found.offline?.let { off ->
                        Surface(color = cs.surfaceContainerHigh, shape = RoundedCornerShape(12.dp), border = BorderStroke(2.dp, c.info)) {
                            Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Text(RouteMessages.OFFLINE, color = c.info, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                                RouteFormat.restrictionsAt(off.restrictionsAt)?.let { Text(it, fontWeight = FontWeight.ExtraBold, fontSize = 15.sp) }
                                Text(RouteMessages.OFFLINE_DETAIL, color = cs.onSurfaceVariant, fontSize = 13.sp)
                            }
                        }
                    }
                }
                detail.route is RouteOutcome.NoRoute -> {
                    Text(RouteMessages.NO_ROUTE, color = cs.error, fontWeight = FontWeight.Bold, fontSize = if (grande) 18.sp else 15.sp)
                    detail.route.offline?.let { off ->
                        RouteFormat.restrictionsAt(off.restrictionsAt)?.let { Text(it, color = cs.onSurfaceVariant, fontSize = 13.sp) }
                    }
                }
                detail.route is RouteOutcome.OutsideNetwork ->
                    Text(RouteMessages.outsideNetwork(detail.route.point), color = cs.error, fontWeight = FontWeight.Bold)
                detail.route is RouteOutcome.Error -> Text(detail.route.message, color = cs.error, fontWeight = FontWeight.SemiBold)
                else -> Text("Sin ruta calculada todavía.", color = cs.onSurfaceVariant)
            }
            OutlinedButton(
                onClick = onRecalcular,
                enabled = !detail.routing,
                modifier = Modifier.fillMaxWidth().heightIn(min = if (grande) Medidas.BotonGrande else 48.dp),
                shape = if (grande) Medidas.Grande else Medidas.Pildora,
                border = BorderStroke(if (grande) 3.dp else 1.5.dp, cs.outline),
            ) {
                Icon(Icons.Filled.Refresh, contentDescription = null, tint = cs.onSurface)
                Text(" Recalcular ruta", color = cs.onSurface, fontWeight = FontWeight.Bold, fontSize = if (grande) 18.sp else 15.sp)
            }
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Foto y pila de envíos
// ---------------------------------------------------------------------------------------------------------------

@Composable
internal fun FotoEvidencia(path: String, alto: Dp, modifier: Modifier = Modifier) {
    val bitmap by produceState<ImageBitmap?>(null, path) {
        value = withContext(Dispatchers.IO) { BitmapFactory.decodeFile(path)?.asImageBitmap() }
    }
    val cs = MaterialTheme.colorScheme
    Box(
        modifier.fillMaxWidth().height(alto).clip(Medidas.Ficha).background(cs.surfaceContainerHigh),
        contentAlignment = Alignment.Center,
    ) {
        val b = bitmap
        if (b == null) {
            CircularProgressIndicator(Modifier.size(28.dp), color = cs.primary)
        } else {
            Image(
                bitmap = b,
                contentDescription = "Foto de evidencia",
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
    }
}

@Composable
internal fun EstadoEnvioChip(estado: EstadoEnvio, grande: Boolean) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val (bg, fg, icono) = when (estado) {
        EstadoEnvio.Guardado -> Triple(cs.surfaceContainerHigh, cs.onSurface, Icons.Filled.CloudOff)
        EstadoEnvio.Enviando -> Triple(c.acentoSuave, cs.primary, Icons.Filled.CloudUpload)
        EstadoEnvio.Confirmado -> Triple(c.exitoSuave, c.exito, Icons.Filled.CloudDone)
        EstadoEnvio.Error -> Triple(cs.errorContainer, cs.error, Icons.Filled.ErrorOutline)
    }
    Surface(color = bg, contentColor = fg, shape = Medidas.Pildora) {
        Row(
            Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Icon(icono, contentDescription = null, modifier = Modifier.size(if (grande) 20.dp else 16.dp))
            Text(estado.etiqueta, fontWeight = FontWeight.Bold, fontSize = if (grande) 15.sp else 12.sp)
        }
    }
}

/** Barra de tres pasos del 02/03: Guardado en el teléfono → Enviando → Confirmado por el servidor. */
@Composable
internal fun PasosEnvio(estado: EstadoEnvio, grande: Boolean) {
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current
    val pasos = listOf("Guardado en el teléfono", "Enviando", "Confirmado por el servidor")
    val colores = when (estado) {
        EstadoEnvio.Guardado -> listOf(cs.primary, cs.surfaceContainerHigh, cs.surfaceContainerHigh)
        EstadoEnvio.Enviando -> listOf(c.exito, cs.primary, cs.surfaceContainerHigh)
        EstadoEnvio.Confirmado -> listOf(c.exito, c.exito, c.exito)
        EstadoEnvio.Error -> listOf(c.exito, cs.error, cs.surfaceContainerHigh)
    }
    Row(Modifier.fillMaxWidth().clearAndSetSemantics { }, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        pasos.forEachIndexed { i, texto ->
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                Box(Modifier.fillMaxWidth().height(if (grande) 12.dp else 6.dp).background(colores[i], Medidas.Pildora))
                Text(texto, color = cs.onSurfaceVariant, fontSize = if (grande) 13.sp else 11.sp, lineHeight = if (grande) 16.sp else 13.sp, fontWeight = FontWeight.Bold)
            }
        }
    }
}

/** Pila de envíos (02, pantalla 5) con el tamaño del modo elegido. */
@Composable
internal fun ColaDeEnvios(ui: CuadrillaUi, viewModel: CuadrillaViewModel) {
    val grande = ui.handsFree
    val cs = MaterialTheme.colorScheme
    val hapticos = rememberHapticos()
    val pendientes = ui.unsent.count { EstadoEnvio.de(it, ui.retryingQueue) != EstadoEnvio.Error }
    Column(Modifier.fillMaxSize()) {
        CuadrillaBarra("Envíos", "Volver a mis órdenes", viewModel::backToOrders, grande)
        LazyColumn(
            Modifier.fillMaxSize().padding(horizontal = 16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            item {
                Row(Modifier.fillMaxWidth().padding(top = 4.dp), verticalAlignment = Alignment.Bottom) {
                    Text(
                        "Pila de envíos",
                        fontSize = if (grande) 28.sp else 20.sp,
                        fontWeight = FontWeight.Black,
                        modifier = Modifier.weight(1f).semantics { heading() },
                    )
                    Text(
                        if (pendientes == 1) "1 pendiente" else "$pendientes pendientes",
                        color = cs.onSurfaceVariant,
                        fontSize = if (grande) 17.sp else 13.sp,
                    )
                }
            }
            ui.message?.let { item { AvisoMensaje(ui, grande, viewModel::dismissMessage) } }
            if (ui.unsent.isEmpty()) {
                item {
                    Aviso(
                        TipoAviso.Info,
                        "Todo enviado",
                        "No hay ejecuciones guardadas en este teléfono esperando envío.",
                        grande,
                    )
                }
            } else {
                item {
                    Aviso(
                        TipoAviso.SinConexion,
                        "Guardado en este teléfono",
                        "Cada ejecución se envía una sola vez, con su clave, al volver la señal. Podés reintentar ahora.",
                        grande,
                    )
                }
                item {
                    Button(
                        onClick = { hapticos.toque(); viewModel.retryQueueNow() },
                        enabled = !ui.retryingQueue,
                        modifier = Modifier.fillMaxWidth().heightIn(min = if (grande) Medidas.BotonGrande else Medidas.BotonTurno),
                        shape = if (grande) Medidas.Grande else Medidas.Pildora,
                    ) {
                        if (ui.retryingQueue) {
                            CircularProgressIndicator(Modifier.size(20.dp), color = cs.onPrimary, strokeWidth = 2.dp)
                            Spacer(Modifier.width(10.dp))
                        }
                        Text(
                            if (ui.retryingQueue) "Enviando…" else "Reintentar envío ahora",
                            fontWeight = FontWeight.Black,
                            fontSize = if (grande) 20.sp else 16.sp,
                        )
                    }
                }
                items(ui.unsent, key = { it.idempotencyKey }) { item ->
                    FichaEnvio(item, EstadoEnvio.de(item, ui.retryingQueue), grande, onDescartar = { viewModel.discardPending(item) })
                }
            }
            item { Spacer(Modifier.height(16.dp)) }
        }
    }
}

@Composable
private fun FichaEnvio(item: PendingExecution, estado: EstadoEnvio, grande: Boolean, onDescartar: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    var confirmarDescarte by remember(item.idempotencyKey) { mutableStateOf(false) }
    Surface(
        color = cs.surface,
        shape = if (grande) Medidas.Grande else Medidas.Ficha,
        border = BorderStroke(if (grande) 3.dp else 1.5.dp, if (estado == EstadoEnvio.Error) cs.error else cs.outlineVariant),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(if (grande) 18.dp else 14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    item.ordenResumen,
                    fontWeight = FontWeight.ExtraBold,
                    fontSize = if (grande) 20.sp else 15.sp,
                    modifier = Modifier.weight(1f),
                )
                EstadoEnvioChip(estado, grande)
            }
            PasosEnvio(estado, grande)
            Text(
                "Resultado: ${etiquetaResultado(item.resultado)} · Intentos: ${item.intentos}",
                color = cs.onSurfaceVariant,
                fontSize = if (grande) 16.sp else 13.sp,
            )
            Text(
                "Clave ${item.idempotencyKey.take(8)}",
                color = cs.onSurfaceVariant,
                fontFamily = FontFamily.Monospace,
                fontSize = if (grande) 14.sp else 12.sp,
            )
            item.ultimoError?.let {
                Text(it, color = if (estado == EstadoEnvio.Error) cs.error else cs.onSurface, fontSize = if (grande) 16.sp else 13.sp, fontWeight = FontWeight.SemiBold)
            }
            if (confirmarDescarte) {
                Text(
                    "¿Descartar esta ejecución? No se va a enviar y se borra su foto del teléfono.",
                    fontWeight = FontWeight.Bold,
                    fontSize = if (grande) 17.sp else 14.sp,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(
                        onClick = { confirmarDescarte = false },
                        modifier = Modifier.weight(1f).heightIn(min = if (grande) Medidas.BotonGrande else 48.dp),
                        shape = if (grande) Medidas.Grande else Medidas.Pildora,
                    ) { Text("Conservar", fontWeight = FontWeight.Bold, color = cs.onSurface) }
                    Button(
                        onClick = onDescartar,
                        modifier = Modifier.weight(1f).heightIn(min = if (grande) Medidas.BotonGrande else 48.dp),
                        shape = if (grande) Medidas.Grande else Medidas.Pildora,
                        colors = ButtonDefaults.buttonColors(containerColor = cs.error, contentColor = cs.onError),
                    ) { Text("Descartar", fontWeight = FontWeight.Bold) }
                }
            } else {
                OutlinedButton(
                    onClick = { confirmarDescarte = true },
                    modifier = Modifier.fillMaxWidth().heightIn(min = if (grande) Medidas.BotonGrande else 48.dp),
                    shape = if (grande) Medidas.Grande else Medidas.Pildora,
                    border = BorderStroke(1.5.dp, cs.error),
                ) {
                    Icon(Icons.Filled.Delete, contentDescription = null, tint = cs.error)
                    Text(" Descartar", color = cs.error, fontWeight = FontWeight.Bold)
                }
            }
        }
    }
}
