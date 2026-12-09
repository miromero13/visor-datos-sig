package com.visordatossig.alerta.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

/** Dirección 03 Ruta segura (modo Ciudadano): carteles verdes viales sobre fondo claro, avisos en amarillo. */
object RutaSegura {
    val Sign = Color(0xFF0B5A34)
    val Sign2 = Color(0xFF0E6B3F)
    val OnSign = Color(0xFFFFFFFF)
    val Paper = Color(0xFFF5F5F0)
    val Card = Color(0xFFFFFFFF)
    val Line = Color(0xFFCFD3CB)
    val Ink = Color(0xFF111511)
    val Muted = Color(0xFF4B524C)
    val Warn = Color(0xFFFFCC00)
    val OnWarn = Color(0xFF111511)
    val Haz = Color(0xFFB23C00)
    val Bad = Color(0xFFA3162B)
    val BadSoft = Color(0xFFFDE7EA)
    val InfoSoft = Color(0xFFE4EDFF)
}

/** Dirección 01 Modo misión (modo Cuadrilla): alto contraste oscuro, acento ámbar. */
object ModoMision {
    val Bg = Color(0xFF0C0E0D)
    val Surface = Color(0xFF171B18)
    val Surface2 = Color(0xFF222823)
    val Line = Color(0xFF3B443D)
    val LineStrong = Color(0xFF5B665D)
    val Text = Color(0xFFF3F5F0)
    val Muted = Color(0xFFBCC4BB)
    val Accent = Color(0xFFFFB81C)
    val OnAccent = Color(0xFF111111)
    val Red = Color(0xFFFF6B5E)
    val OnRed = Color(0xFF111111)
    val Ok = Color(0xFF5FD68A)
    val OnOk = Color(0xFF08210F)
    val Info = Color(0xFF86C8FF)
}

private val CiudadanoColors = lightColorScheme(
    primary = RutaSegura.Sign,
    onPrimary = RutaSegura.OnSign,
    secondary = RutaSegura.Warn,
    onSecondary = RutaSegura.OnWarn,
    tertiary = RutaSegura.Haz,
    onTertiary = Color.White,
    background = RutaSegura.Paper,
    onBackground = RutaSegura.Ink,
    surface = RutaSegura.Card,
    onSurface = RutaSegura.Ink,
    onSurfaceVariant = RutaSegura.Muted,
    outline = RutaSegura.Line,
    error = RutaSegura.Bad,
    errorContainer = RutaSegura.BadSoft,
)

private val MisionColors = darkColorScheme(
    primary = ModoMision.Accent,
    onPrimary = ModoMision.OnAccent,
    background = ModoMision.Bg,
    onBackground = ModoMision.Text,
    surface = ModoMision.Surface,
    onSurface = ModoMision.Text,
    surfaceVariant = ModoMision.Surface2,
    onSurfaceVariant = ModoMision.Muted,
    outline = ModoMision.Line,
)

@Composable
fun AlertaTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = CiudadanoColors, content = content)
}

@Composable
fun MisionTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = MisionColors, content = content)
}
