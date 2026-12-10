package com.visordatossig.alerta.ui.components

import android.provider.Settings
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.ui.theme.BotonTema
import com.visordatossig.alerta.ui.theme.LocalAlertaColors

/** Piezas comunes del modo Ciudadano sobre el tema (S22): todo color sale de MaterialTheme y [LocalAlertaColors]. */
object AlertaShapes {
    val Panel = RoundedCornerShape(18.dp)
    val Control = RoundedCornerShape(14.dp)
    val Sheet = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)
}

/** Rótulo pequeño en mayúsculas y monoespaciado («CÓDIGO DE SEGUIMIENTO»), como `.sec-t` del 01. */
@Composable
fun SectionLabel(text: String, modifier: Modifier = Modifier, color: Color = MaterialTheme.colorScheme.onSurfaceVariant) {
    Text(
        text.uppercase(),
        modifier = modifier,
        style = TextStyle(fontFamily = FontFamily.Monospace, fontSize = 11.sp, letterSpacing = 0.9.sp, fontWeight = FontWeight.SemiBold),
        color = color,
    )
}

val MonoStyle = TextStyle(fontFamily = FontFamily.Monospace)

/**
 * Barra superior de las pantallas completas del modo Ciudadano: volver, título y [BotonTema] (el cambio de tema queda
 * a mano en cada pantalla, S22).
 */
@Composable
fun AlertaTopBar(
    title: String,
    onBack: (() -> Unit)?,
    backLabel: String = "Volver",
    trailing: @Composable RowScope.() -> Unit = {},
) {
    Surface(color = MaterialTheme.colorScheme.background) {
        Row(
            Modifier.fillMaxWidth().statusBarsPadding().padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (onBack != null) IconSquareButton(Icons.AutoMirrored.Filled.ArrowBack, backLabel, onBack)
            Text(
                title,
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.weight(1f).semantics { heading() },
                maxLines = 2,
            )
            trailing()
            BotonTema(tint = MaterialTheme.colorScheme.onSurface)
        }
    }
}

/** Botón cuadrado de 44 dp con borde (`.iconbtn` del 01). */
@Composable
fun IconSquareButton(icon: ImageVector, label: String, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val colors = LocalAlertaColors.current
    IconButton(
        onClick = onClick,
        modifier = modifier
            .size(48.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(colors.panel)
            .border(1.dp, colors.panelBorde, RoundedCornerShape(12.dp)),
    ) { Icon(icon, contentDescription = label, tint = MaterialTheme.colorScheme.onSurface) }
}

/** Panel flotante sobre el mapa: vidrio del tema con borde fino (`.brand`, `.search` del 01). */
@Composable
fun GlassPanel(modifier: Modifier = Modifier, shape: RoundedCornerShape = AlertaShapes.Control, content: @Composable () -> Unit) {
    val colors = LocalAlertaColors.current
    Surface(
        modifier = modifier,
        shape = shape,
        color = colors.vidrio,
        contentColor = MaterialTheme.colorScheme.onSurface,
        border = BorderStroke(1.dp, colors.panelBorde),
        shadowElevation = if (colors.oscuro) 0.dp else 3.dp,
        content = content,
    )
}

enum class BannerKind { Aviso, Error, Info }

/** Aviso en línea (`.banner.warn`, `.banner.err`, `.alert.pending`, `.alert.error` del 01). */
@Composable
fun AlertaBanner(
    kind: BannerKind,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    title: String? = null,
    body: String? = null,
    action: (@Composable () -> Unit)? = null,
) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    val (bg, fg, line) = when (kind) {
        BannerKind.Aviso -> Triple(colors.aviso, colors.onAviso, colors.avisoBorde)
        BannerKind.Error -> Triple(colors.peligroSuave, colors.onPeligroSuave, scheme.error)
        BannerKind.Info -> Triple(colors.acentoSuave, scheme.onSurface, colors.panelBorde)
    }
    Surface(modifier = modifier.fillMaxWidth(), shape = RoundedCornerShape(14.dp), color = bg, contentColor = fg, border = BorderStroke(1.dp, line)) {
        Row(Modifier.padding(horizontal = 12.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            if (icon != null) {
                Icon(icon, contentDescription = null, modifier = Modifier.size(20.dp))
                Spacer(Modifier.width(10.dp))
            }
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                title?.let { Text(it, fontWeight = FontWeight.Bold, style = MaterialTheme.typography.bodyMedium) }
                body?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
            }
            if (action != null) {
                Spacer(Modifier.width(8.dp))
                action()
            }
        }
    }
}

/** Píldora de estado (`.status` del 01). */
@Composable
fun StatusPill(text: String, background: Color, content: Color, border: Color, modifier: Modifier = Modifier, icon: ImageVector? = null) {
    Row(
        modifier
            .clip(CircleShape)
            .background(background)
            .border(1.dp, border, CircleShape)
            .padding(horizontal = 12.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        if (icon != null) Icon(icon, contentDescription = null, tint = content, modifier = Modifier.size(16.dp))
        Text(text, color = content, fontWeight = FontWeight.Bold, style = MaterialTheme.typography.labelLarge)
    }
}

/** Selector de dos opciones (`.seg2` del 01) con semántica de grupo de opciones. */
@Composable
fun SegmentedTwo(
    options: List<Pair<String, ImageVector>>,
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Row(
        modifier
            .fillMaxWidth()
            .clip(AlertaShapes.Control)
            .background(colors.panel)
            .border(1.dp, colors.panelBorde, AlertaShapes.Control)
            .padding(4.dp)
            .selectableGroup(),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        options.forEachIndexed { index, (label, icon) ->
            val on = index == selected
            Row(
                Modifier
                    .weight(1f)
                    .heightIn(min = 48.dp)
                    .clip(RoundedCornerShape(10.dp))
                    .background(if (on) scheme.surfaceContainerHigh else Color.Transparent)
                    .then(if (on) Modifier.border(1.dp, scheme.primary, RoundedCornerShape(10.dp)) else Modifier)
                    .selectable(selected = on, role = Role.RadioButton, onClick = { onSelect(index) }),
                horizontalArrangement = Arrangement.Center,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(icon, contentDescription = null, tint = if (on) scheme.onSurface else scheme.onSurfaceVariant, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text(label, color = if (on) scheme.onSurface else scheme.onSurfaceVariant, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal)
            }
        }
    }
}

/** Punto de color de una categoría dentro de un cuadro (`.ico` del 01). */
@Composable
fun CategoriaBadge(categoria: String?, modifier: Modifier = Modifier, size: Int = 44) {
    val colors = LocalAlertaColors.current
    val tint = CategoriaColores.color(categoria, colors.oscuro)
    Box(
        modifier
            .size(size.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(tint.copy(alpha = if (colors.oscuro) 0.16f else 0.12f))
            .border(1.dp, tint.copy(alpha = 0.55f), RoundedCornerShape(12.dp)),
        contentAlignment = Alignment.Center,
    ) { Icon(CategoriaColores.icono(categoria), contentDescription = null, tint = tint, modifier = Modifier.size((size * 0.5f).dp)) }
}

/** «Reducir movimiento»: con las animaciones del sistema apagadas no se anima nada propio. */
@Composable
fun rememberReducedMotion(): Boolean {
    val context = LocalContext.current
    return remember(context) {
        runCatching { Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f }.getOrDefault(false)
    }
}
