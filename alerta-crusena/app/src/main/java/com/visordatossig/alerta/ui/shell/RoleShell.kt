package com.visordatossig.alerta.ui.shell

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.FactCheck
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.AdminPanelSettings
import androidx.compose.material.icons.filled.Construction
import androidx.compose.material.icons.filled.Map
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalUriHandler
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.visordatossig.alerta.auth.AccountDeletionMessages
import com.visordatossig.alerta.config.AppConfig
import com.visordatossig.alerta.network.Cuenta
import com.visordatossig.alerta.offline.OfflineCopyTexts
import com.visordatossig.alerta.push.AlertaNotifications
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.NotificationTarget
import com.visordatossig.alerta.push.PushRegistrar
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.defaultMode
import com.visordatossig.alerta.ui.cuadrilla.CuadrillaScreen
import com.visordatossig.alerta.ui.AccountDeletionUi
import com.visordatossig.alerta.ui.modes.AdministradorScreen
import com.visordatossig.alerta.ui.modes.CiudadanoScreen
import com.visordatossig.alerta.ui.validador.ValidadorScreen
import com.visordatossig.alerta.ui.theme.BotonTema
import com.visordatossig.alerta.ui.theme.RutaSegura

/** Modo que abre un aviso tocado (PT-28, PT-47; T29: el cambio de estado de un reporte propio abre «Mis reportes»). */
fun NotificationTarget.mode(): Mode = when (this) {
    is NotificationTarget.IncidenteCerca -> Mode.Ciudadano
    is NotificationTarget.ReportePendiente -> Mode.Validador
    is NotificationTarget.CambioEstadoReporte -> Mode.Ciudadano
}

/**
 * Carcasa por rol: solo registra los destinos de los modos que la cuenta tiene según `GET /api/cuentas/yo`
 * (el servidor es la autoridad; la app solo decide qué mostrar). Con más de un modo aparece la barra para cambiar.
 * Una pantalla completa con barra propia (reporte, mis reportes, mis lugares) oculta la de la carcasa (L31).
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun RoleShell(
    cuenta: Cuenta,
    modes: List<Mode>,
    notice: String?,
    mapStyleUrl: String,
    push: PushRegistrar,
    notifications: NotificationRouter,
    onSignOut: () -> Unit,
    deletion: AccountDeletionUi = AccountDeletionUi(),
    onDeleteAccount: () -> Unit = {},
    onDismissDeletionError: () -> Unit = {},
) {
    val start = defaultMode(modes)
    if (start == null) {
        NoRoleScreen(onSignOut)
        return
    }
    NotificationPermissionRequest(push)
    key(modes) {
        val navController = rememberNavController()
        val backStack by navController.currentBackStackEntryAsState()
        val current = modes.firstOrNull { it.route == backStack?.destination?.route } ?: start
        var childOwnsTopBar by remember { mutableStateOf(false) }
        var pushSettings by remember { mutableStateOf(false) }
        var offlineCopy by remember { mutableStateOf(false) }
        var deleteAccount by remember { mutableStateOf(false) }

        // Aviso tocado: se va al modo que lo muestra; ese modo lo consume. Si la cuenta no tiene el modo, se descarta.
        val target by notifications.target.collectAsStateWithLifecycle()
        LaunchedEffect(target) {
            val pending = target ?: return@LaunchedEffect
            val mode = pending.mode()
            if (mode !in modes) notifications.consume(pending)
            else if (mode != current) navController.navigate(mode.route) {
                popUpTo(navController.graph.findStartDestination().id) { saveState = true }
                launchSingleTop = true
                restoreState = true
            }
        }

        Scaffold(
            topBar = {
                if (!childOwnsTopBar) {
                    TopAppBar(
                        title = { Text(current.label) },
                        colors = TopAppBarDefaults.topAppBarColors(
                            containerColor = MaterialTheme.colorScheme.surface,
                            titleContentColor = MaterialTheme.colorScheme.onSurface,
                            actionIconContentColor = MaterialTheme.colorScheme.onSurface,
                        ),
                        actions = {
                            BotonTema()
                            AccountMenu(
                                cuenta,
                                onPushSettings = { pushSettings = true },
                                onOfflineCopy = if (modes.any { it != Mode.Ciudadano }) ({ offlineCopy = true }) else null,
                                onSignOut = onSignOut,
                                onDeleteAccount = { deleteAccount = true },
                            )
                        },
                    )
                }
            },
            bottomBar = {
                if (modes.size > 1) {
                    NavigationBar {
                        modes.forEach { mode ->
                            NavigationBarItem(
                                selected = mode == current,
                                onClick = {
                                    navController.navigate(mode.route) {
                                        popUpTo(navController.graph.findStartDestination().id) { saveState = true }
                                        launchSingleTop = true
                                        restoreState = true
                                    }
                                },
                                icon = { Icon(mode.icon(), contentDescription = null) },
                                label = { Text(mode.label) },
                            )
                        }
                    }
                }
            },
        ) { padding ->
            // consumeWindowInsets: la barra propia de una pantalla completa no vuelve a sumar la barra de estado.
            Column(Modifier.fillMaxSize().padding(padding).consumeWindowInsets(padding)) {
                if (notice != null) {
                    Surface(color = RutaSegura.Warn, modifier = Modifier.fillMaxWidth()) {
                        Text(notice, color = RutaSegura.OnWarn, modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp))
                    }
                }
                NavHost(navController, startDestination = start.route, modifier = Modifier.fillMaxSize()) {
                    modes.forEach { mode ->
                        composable(mode.route) {
                            when (mode) {
                                Mode.Ciudadano -> CiudadanoScreen(mapStyleUrl, onOwnsTopBar = { childOwnsTopBar = it })
                                Mode.Validador -> ValidadorScreen()
                                Mode.Cuadrilla -> CuadrillaScreen(mapStyleUrl, onOwnsTopBar = { childOwnsTopBar = it })
                                Mode.Administrador -> AdministradorScreen()
                            }
                        }
                    }
                }
            }
        }
        if (pushSettings) PushSettingsDialog(isValidador = Mode.Validador in modes, onDismiss = { pushSettings = false })
        if (offlineCopy) OfflineCopyDialog(onDismiss = { offlineCopy = false })
        if (deleteAccount || deletion.deleting || deletion.error != null) {
            DeleteAccountDialog(
                deletion = deletion,
                onConfirm = onDeleteAccount,
                onDismiss = {
                    deleteAccount = false
                    onDismissDeletionError()
                },
            )
        }
    }
}

/** «Eliminar mi cuenta» (Play: eliminación desde la app; `DELETE /api/cuentas/yo`). Al confirmarse, la app sale sola. */
@Composable
private fun DeleteAccountDialog(deletion: AccountDeletionUi, onConfirm: () -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = { if (!deletion.deleting) onDismiss() },
        title = { Text(AccountDeletionMessages.MENU) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(AccountDeletionMessages.CONFIRM)
                if (deletion.deleting) CircularProgressIndicator()
                deletion.error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
        confirmButton = {
            TextButton(onClick = onConfirm, enabled = !deletion.deleting) {
                Text(AccountDeletionMessages.CONFIRM_BUTTON, color = MaterialTheme.colorScheme.error)
            }
        },
        dismissButton = { TextButton(onClick = onDismiss, enabled = !deletion.deleting) { Text("Cancelar") } },
    )
}

/**
 * Android 13+: el permiso de notificaciones se pide una vez al entrar con sesión, solo si la compilación tiene FCM.
 * Después se puede activar desde «Avisos en este teléfono».
 */
@Composable
private fun NotificationPermissionRequest(push: PushRegistrar) {
    if (!push.configured || Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return
    val context = LocalContext.current
    var asked by rememberSaveable { mutableStateOf(false) }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { push.scheduleSync() }
    LaunchedEffect(Unit) {
        if (!asked && !AlertaNotifications.permissionGranted(context)) {
            asked = true
            launcher.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
    }
}

private fun Mode.icon(): ImageVector = when (this) {
    Mode.Ciudadano -> Icons.Filled.Map
    Mode.Validador -> Icons.AutoMirrored.Filled.FactCheck
    Mode.Cuadrilla -> Icons.Filled.Construction
    Mode.Administrador -> Icons.Filled.AdminPanelSettings
}

@Composable
private fun AccountMenu(
    cuenta: Cuenta,
    onPushSettings: () -> Unit,
    onOfflineCopy: (() -> Unit)?,
    onSignOut: () -> Unit,
    onDeleteAccount: () -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    val uri = LocalUriHandler.current
    IconButton(onClick = { open = true }) { Icon(Icons.Filled.AccountCircle, contentDescription = "Tu cuenta") }
    DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
        val who = listOfNotNull(cuenta.nombre, cuenta.email).distinct()
        who.forEach { line -> DropdownMenuItem(text = { Text(line) }, onClick = {}, enabled = false) }
        if (who.isNotEmpty()) HorizontalDivider()
        DropdownMenuItem(text = { Text("Avisos en este teléfono") }, onClick = { open = false; onPushSettings() })
        // Solo cuentas del equipo (Validador, Cuadrilla, Administrador): la ciudadanía no descarga la copia.
        if (onOfflineCopy != null) DropdownMenuItem(text = { Text(OfflineCopyTexts.MENU) }, onClick = { open = false; onOfflineCopy() })
        DropdownMenuItem(text = { Text("Aviso de privacidad") }, onClick = { open = false; runCatching { uri.openUri(AppConfig.PRIVACY_URL) } })
        DropdownMenuItem(text = { Text("Cerrar sesión") }, onClick = { open = false; onSignOut() })
        HorizontalDivider()
        DropdownMenuItem(
            text = { Text(AccountDeletionMessages.MENU, color = MaterialTheme.colorScheme.error) },
            onClick = { open = false; onDeleteAccount() },
        )
    }
}

@Composable
private fun NoRoleScreen(onSignOut: () -> Unit) {
    Column(
        Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            "Tu cuenta no tiene ningún rol de Alerta Cruceña. Si creés que es un error, pedile ayuda a una persona administradora.",
            style = MaterialTheme.typography.titleMedium,
            textAlign = TextAlign.Center,
        )
        OutlinedButton(onClick = onSignOut) { Text("Cerrar sesión") }
    }
}
