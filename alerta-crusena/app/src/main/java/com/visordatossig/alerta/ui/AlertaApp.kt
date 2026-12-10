package com.visordatossig.alerta.ui

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import com.visordatossig.alerta.ui.components.AlertaBanner
import com.visordatossig.alerta.ui.components.AlertaShapes
import com.visordatossig.alerta.ui.components.BannerKind
import com.visordatossig.alerta.ui.theme.BotonTema
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.zIndex
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.ui.shell.RoleShell

/** Raíz: sin sesión solo existe la pantalla de ingreso (no se puede reportar sin iniciar sesión). */
@Composable
fun AlertaApp(viewModel: SessionViewModel = hiltViewModel()) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val deletion by viewModel.deletion.collectAsStateWithLifecycle()
    val context = LocalContext.current
    Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        when (val s = state) {
            AppState.Loading -> CenteredProgress()
            is AppState.SignedOut -> SignInScreen(
                state = s,
                googleConfigured = viewModel.config.googleSignInConfigured,
                onSignIn = { context.findActivity()?.let(viewModel::signIn) },
            )
            is AppState.SignedIn -> RoleShell(
                cuenta = s.cuenta,
                deletion = deletion,
                onDeleteAccount = viewModel::deleteAccount,
                onDismissDeletionError = viewModel::dismissDeletionError,
                modes = s.modes,
                notice = s.notice,
                mapStyleUrl = viewModel.config.mapStyleUrl,
                push = viewModel.push,
                notifications = viewModel.notifications,
                onSignOut = viewModel::signOut,
            )
            is AppState.Unavailable -> UnavailableScreen(s.message, onRetry = viewModel::loadAccount, onSignOut = viewModel::signOut)
        }
    }
}

/** Carga inicial (sesión y cuenta): marca, progreso y [BotonTema] a mano (S22). */
@Composable
private fun CenteredProgress() {
    Box(Modifier.fillMaxSize().safeDrawingPadding()) {
        BotonTema(Modifier.align(Alignment.TopEnd).zIndex(1f).padding(8.dp), tint = MaterialTheme.colorScheme.onSurface)
        Column(
            Modifier.fillMaxSize().semantics { liveRegion = LiveRegionMode.Polite },
            verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            CircularProgressIndicator()
            Text("Alerta Cruceña", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
            Text("Cargando tu cuenta…", color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun UnavailableScreen(message: String, onRetry: () -> Unit, onSignOut: () -> Unit) {
    Box(Modifier.fillMaxSize().safeDrawingPadding()) {
        BotonTema(Modifier.align(Alignment.TopEnd).zIndex(1f).padding(8.dp), tint = MaterialTheme.colorScheme.onSurface)
        Column(
            Modifier.fillMaxSize().padding(24.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            AlertaBanner(BannerKind.Error, Modifier.semantics { liveRegion = LiveRegionMode.Polite }, icon = Icons.Filled.CloudOff, body = message)
            Button(onClick = onRetry, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), shape = AlertaShapes.Control) { Text("Volver a intentar") }
            OutlinedButton(onClick = onSignOut, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = AlertaShapes.Control) { Text("Cerrar sesión") }
        }
    }
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
