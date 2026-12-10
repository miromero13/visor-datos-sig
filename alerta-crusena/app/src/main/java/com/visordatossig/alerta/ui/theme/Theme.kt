package com.visordatossig.alerta.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import com.visordatossig.alerta.settings.TemaPreferencia

/** Colores que los roles de Material no cubren (reporte, aviso, éxito, foco, paneles de vidrio, chips sobre el mapa). */
@Immutable
data class AlertaColors(
    val oscuro: Boolean,
    val reporte: Color,
    val onReporte: Color,
    val aviso: Color,
    val onAviso: Color,
    val avisoBorde: Color,
    val exito: Color,
    val onExito: Color,
    val exitoSuave: Color,
    val peligroSuave: Color,
    val onPeligroSuave: Color,
    val acentoSuave: Color,
    val info: Color,
    val foco: Color,
    val panel: Color,
    val panelBorde: Color,
    val vidrio: Color,
    val chipMapa: Color,
    val onChipMapa: Color,
    val fondoMapa: Color,
) {
    companion object {
        /** «Turno en una pantalla» (02). El 02 no define --haz: el naranja de reporte usa su --focus. */
        val Claro = AlertaColors(
            oscuro = false,
            reporte = Turno.Focus,
            onReporte = Turno.OnAcc,
            aviso = Turno.WarnBg,
            onAviso = Turno.WarnTx,
            avisoBorde = Turno.WarnLine,
            exito = Turno.Ok,
            onExito = Turno.OnAcc,
            exitoSuave = Turno.OkSoft,
            peligroSuave = Turno.RedSoft,
            onPeligroSuave = Turno.OnRedSoft,
            acentoSuave = Turno.AccSoft,
            info = Turno.Acc,
            foco = Turno.Focus,
            panel = Turno.Surf,
            panelBorde = Turno.Line,
            vidrio = Turno.Attr,
            chipMapa = Turno.Attr,
            onChipMapa = Turno.Tx,
            fondoMapa = Turno.MapBg,
        )

        /** «Radar de calle» (01) / «Manos libres» (03). */
        val Oscuro = AlertaColors(
            oscuro = true,
            reporte = Radar.Haz,
            onReporte = Radar.Bg,
            aviso = Radar.WarnBg,
            onAviso = Radar.WarnTx,
            avisoBorde = Radar.WarnLine,
            exito = Radar.Ok,
            onExito = Radar.Bg,
            exitoSuave = Radar.AccSoft,
            peligroSuave = Radar.DangerSoft,
            onPeligroSuave = Radar.OnDangerSoft,
            acentoSuave = Radar.AccSoft,
            info = Radar.Info,
            foco = Radar.Focus,
            panel = Radar.Panel,
            panelBorde = Radar.Line,
            vidrio = Radar.Glass,
            chipMapa = Radar.Attr,
            onChipMapa = Radar.OnAttr,
            fondoMapa = Radar.Bg,
        )
    }
}

val LocalAlertaColors = staticCompositionLocalOf { AlertaColors.Claro }

/** Tema elegido y cómo cambiarlo; lo usa [BotonTema]. */
@Immutable
data class TemaControl(val preferencia: TemaPreferencia, val oscuro: Boolean, val alternar: () -> Unit)

val LocalTemaControl = staticCompositionLocalOf { TemaControl(TemaPreferencia.Sistema, oscuro = false, alternar = {}) }

private val ClaroScheme = lightColorScheme(
    primary = Turno.Acc,
    onPrimary = Turno.OnAcc,
    primaryContainer = Turno.AccSoft,
    onPrimaryContainer = Turno.Tx,
    secondary = Turno.Ok,
    onSecondary = Turno.OnAcc,
    secondaryContainer = Turno.OkSoft,
    onSecondaryContainer = Turno.Tx,
    tertiary = Turno.Focus,
    onTertiary = Turno.OnAcc,
    background = Turno.Bg,
    onBackground = Turno.Tx,
    surface = Turno.Bg,
    onSurface = Turno.Tx,
    surfaceVariant = Turno.Surf,
    onSurfaceVariant = Turno.Mut,
    surfaceTint = Turno.Acc,
    surfaceContainerLowest = Turno.Bg,
    surfaceContainerLow = Turno.Surf,
    surfaceContainer = Turno.Surf,
    surfaceContainerHigh = Turno.Surf2,
    surfaceContainerHighest = Turno.Surf2,
    outline = Turno.LineStrong,
    outlineVariant = Turno.Line,
    error = Turno.Red,
    onError = Turno.OnRed,
    errorContainer = Turno.RedSoft,
    onErrorContainer = Turno.OnRedSoft,
)

private val OscuroScheme = darkColorScheme(
    primary = Radar.Acc,
    onPrimary = Radar.OnAcc,
    primaryContainer = Radar.AccSoft,
    onPrimaryContainer = Radar.Text,
    secondary = Radar.Ok,
    onSecondary = Radar.Bg,
    secondaryContainer = Radar.Panel2,
    onSecondaryContainer = Radar.Text,
    tertiary = Radar.Haz,
    onTertiary = Radar.Bg,
    background = Radar.Bg,
    onBackground = Radar.Text,
    surface = Radar.Panel,
    onSurface = Radar.Text,
    surfaceVariant = Radar.Panel2,
    onSurfaceVariant = Radar.Muted,
    surfaceTint = Radar.Acc,
    surfaceContainerLowest = Radar.Bg,
    surfaceContainerLow = Radar.Panel,
    surfaceContainer = Radar.Panel,
    surfaceContainerHigh = Radar.Panel2,
    surfaceContainerHighest = Radar.Panel2,
    outline = Radar.LineStrong,
    outlineVariant = Radar.Line,
    error = Radar.Danger,
    onError = Radar.Bg,
    errorContainer = Radar.DangerSoft,
    onErrorContainer = Radar.OnDangerSoft,
)

fun alertaColorScheme(oscuro: Boolean): ColorScheme = if (oscuro) OscuroScheme else ClaroScheme

/**
 * Tema de toda la app (S22): claro «Turno» u oscuro «Radar», según [tema] ([TemaPreferencia.Sistema] sigue al
 * teléfono). [onTemaChange] recibe la elección del [BotonTema].
 */
@Composable
fun AlertaTheme(
    tema: TemaPreferencia = TemaPreferencia.Sistema,
    onTemaChange: (TemaPreferencia) -> Unit = {},
    content: @Composable () -> Unit,
) {
    val sistemaOscuro = isSystemInDarkTheme()
    val oscuro = tema.esOscuro(sistemaOscuro)
    val control = TemaControl(tema, oscuro) { onTemaChange(tema.alternado(sistemaOscuro)) }
    CompositionLocalProvider(LocalTemaControl provides control) {
        TemaColores(oscuro, content)
    }
}

@Composable
private fun TemaColores(oscuro: Boolean, content: @Composable () -> Unit) {
    CompositionLocalProvider(LocalAlertaColors provides if (oscuro) AlertaColors.Oscuro else AlertaColors.Claro) {
        MaterialTheme(colorScheme = alertaColorScheme(oscuro), content = content)
    }
}

/**
 * Las pantallas de Cuadrilla (T45c) ya siguen el tema elegido (claro «Turno» u oscuro «Radar»/«Manos libres»): este
 * contenedor no cambia nada y queda solo por compatibilidad.
 */
@Composable
fun MisionTheme(content: @Composable () -> Unit) = content()

/** Nombres de la dirección anterior (modo Ciudadano), ahora tomados del tema actual hasta rediseñar las pantallas. */
object RutaSegura {
    val Sign: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.primary
    val Sign2: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.primary
    val OnSign: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onPrimary
    val Paper: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.surfaceVariant
    val Card: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.surface
    val Line: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.outlineVariant
    val Ink: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onSurface
    val Muted: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onSurfaceVariant
    val Warn: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.aviso
    val OnWarn: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.onAviso
    val Haz: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.reporte
    val Bad: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.error
    val BadSoft: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.errorContainer
    val InfoSoft: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.primaryContainer
}

/**
 * Nombres de la dirección anterior (modo Cuadrilla), ahora tomados del tema actual: siguen al modo claro u oscuro.
 * Las pantallas de Cuadrilla (T45c) usan directamente MaterialTheme y [LocalAlertaColors].
 */
object ModoMision {
    val Bg: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.background
    val Surface: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.surface
    val Surface2: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.surfaceContainerHigh
    val Line: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.outlineVariant
    val LineStrong: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.outline
    val Text: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onSurface
    val Muted: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onSurfaceVariant
    val Accent: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.primary
    val OnAccent: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onPrimary
    val Red: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.error
    val OnRed: Color @Composable @ReadOnlyComposable get() = MaterialTheme.colorScheme.onError
    val Ok: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.exito
    val OnOk: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.onExito
    val Info: Color @Composable @ReadOnlyComposable get() = LocalAlertaColors.current.info
}
