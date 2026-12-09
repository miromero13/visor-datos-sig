package com.visordatossig.alerta.ui

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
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

@Composable
private fun CenteredProgress() {
    Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
        CircularProgressIndicator()
    }
}

@Composable
private fun UnavailableScreen(message: String, onRetry: () -> Unit, onSignOut: () -> Unit) {
    Column(
        Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(message, style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
        Button(onClick = onRetry) { Text("Volver a intentar") }
        OutlinedButton(onClick = onSignOut) { Text("Cerrar sesión") }
    }
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
