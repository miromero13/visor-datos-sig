package com.visordatossig.alerta.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.visordatossig.alerta.auth.GoogleMessages
import com.visordatossig.alerta.ui.theme.RutaSegura

/** Ingreso con Google (obligatorio): cartel verde con doble borde de la dirección 03 Ruta segura. */
@Composable
fun SignInScreen(state: AppState.SignedOut, googleConfigured: Boolean, onSignIn: () -> Unit) {
    Column(
        Modifier.fillMaxSize().safeDrawingPadding().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(20.dp, Alignment.CenterVertically),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        RoadSign {
            Text("Alerta Cruceña", style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold, color = RutaSegura.OnSign)
            Text(
                "Reportá lo que pasa en tu calle y encontrá una ruta segura.",
                style = MaterialTheme.typography.bodyLarge,
                color = RutaSegura.OnSign,
                textAlign = TextAlign.Center,
            )
        }
        Text(
            "Para reportar necesitás ingresar con tu cuenta de Google. Tu reporte lo revisa una persona antes de publicarse.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
        Button(
            onClick = onSignIn,
            enabled = googleConfigured && !state.signingIn,
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            shape = RoundedCornerShape(12.dp),
            colors = ButtonDefaults.buttonColors(containerColor = RutaSegura.Sign),
        ) {
            if (state.signingIn) CircularProgressIndicator(Modifier.size(20.dp), color = RutaSegura.OnSign, strokeWidth = 2.dp)
            else Text("Ingresá con Google", style = MaterialTheme.typography.titleMedium)
        }
        val message = state.message ?: GoogleMessages.NOT_CONFIGURED.takeUnless { googleConfigured }
        if (message != null) {
            Surface(
                color = RutaSegura.InfoSoft,
                shape = RoundedCornerShape(10.dp),
                modifier = Modifier.fillMaxWidth().semantics { liveRegion = LiveRegionMode.Polite },
            ) {
                Text(message, modifier = Modifier.padding(14.dp), style = MaterialTheme.typography.bodyMedium)
            }
        }
        Spacer(Modifier.heightIn(min = 8.dp))
    }
}

/** Cartel vial verde con doble borde blanco (Ruta segura). */
@Composable
fun RoadSign(modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    Column(
        modifier
            .fillMaxWidth()
            .background(RutaSegura.Sign, RoundedCornerShape(12.dp))
            .padding(4.dp)
            .border(BorderStroke(2.dp, RutaSegura.OnSign), RoundedCornerShape(9.dp))
            .padding(horizontal = 16.dp, vertical = 14.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) { content() }
}
