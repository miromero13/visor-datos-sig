package com.visordatossig.alerta.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Info
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.zIndex
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.visordatossig.alerta.auth.GoogleMessages
import com.visordatossig.alerta.ui.components.AlertaBanner
import com.visordatossig.alerta.ui.components.AlertaShapes
import com.visordatossig.alerta.ui.components.BannerKind
import com.visordatossig.alerta.ui.components.SectionLabel
import com.visordatossig.alerta.ui.theme.BotonTema
import com.visordatossig.alerta.ui.theme.LocalAlertaColors

/**
 * Ingreso con Google (obligatorio) con el lenguaje del 01 «Radar de calle» (S22): marca con el punto de acento, panel
 * y botón principal del tema, y el [BotonTema] arriba a la derecha.
 */
@Composable
fun SignInScreen(state: AppState.SignedOut, googleConfigured: Boolean, onSignIn: () -> Unit) {
    val colors = LocalAlertaColors.current
    val scheme = MaterialTheme.colorScheme
    Box(
        Modifier
            .fillMaxSize()
            .background(Brush.verticalGradient(listOf(colors.acentoSuave, scheme.background, scheme.background)))
            .safeDrawingPadding()
    ) {
        BotonTema(Modifier.align(Alignment.TopEnd).zIndex(1f).padding(8.dp), tint = scheme.onSurface)
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 24.dp, vertical = 32.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            BrandMark()
            Text(
                "Alerta Cruceña",
                style = MaterialTheme.typography.headlineLarge,
                fontWeight = FontWeight.Bold,
                textAlign = TextAlign.Center,
                modifier = Modifier.semantics { heading() },
            )
            Text(
                "Reportá lo que pasa en tu calle y encontrá una ruta segura.",
                style = MaterialTheme.typography.titleMedium,
                color = scheme.onSurfaceVariant,
                textAlign = TextAlign.Center,
            )
            Surface(
                shape = AlertaShapes.Panel,
                color = colors.panel,
                border = BorderStroke(1.dp, colors.panelBorde),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    SectionLabel("Ingreso")
                    Text(
                        "Para reportar necesitás ingresar con tu cuenta de Google. Tu reporte lo revisa una persona antes de publicarse.",
                        style = MaterialTheme.typography.bodyMedium,
                    )
                    Button(
                        onClick = onSignIn,
                        enabled = googleConfigured && !state.signingIn,
                        modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                        shape = AlertaShapes.Control,
                    ) {
                        if (state.signingIn) {
                            CircularProgressIndicator(Modifier.size(20.dp), color = scheme.onPrimary, strokeWidth = 2.dp)
                            Spacer(Modifier.width(10.dp))
                            Text("Ingresando…", style = MaterialTheme.typography.titleMedium)
                        } else {
                            Text("Ingresá con Google", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                        }
                    }
                }
            }
            val message = state.message ?: GoogleMessages.NOT_CONFIGURED.takeUnless { googleConfigured }
            if (message != null) {
                AlertaBanner(
                    BannerKind.Info,
                    Modifier.semantics { liveRegion = LiveRegionMode.Polite },
                    icon = Icons.Filled.Info,
                    body = message,
                )
            }
        }
    }
}

/** Punto de acento con halo (`.brand b` del 01). */
@Composable
private fun BrandMark() {
    val scheme = MaterialTheme.colorScheme
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(56.dp).clip(CircleShape).background(scheme.primary.copy(alpha = 0.16f)), contentAlignment = Alignment.Center) {
            Box(Modifier.size(36.dp).clip(CircleShape).background(scheme.primary.copy(alpha = 0.28f)), contentAlignment = Alignment.Center) {
                Box(Modifier.size(18.dp).clip(CircleShape).background(scheme.primary))
            }
        }
    }
}
