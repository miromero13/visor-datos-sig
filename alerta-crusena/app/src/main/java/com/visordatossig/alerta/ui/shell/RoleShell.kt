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
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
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
import com.visordatossig.alerta.push.NotificationPermissionPrompt
import com.visordatossig.alerta.push.NotificationPermissionTexts
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.PushRegistrar
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.ModePreferences
import com.visordatossig.alerta.session.SharedPreferencesStorage
import com.visordatossig.alerta.ui.cuadrilla.CuadrillaScreen
import com.visordatossig.alerta.ui.AccountDeletionUi
import com.visordatossig.alerta.ui.modes.AdministradorScreen
import com.visordatossig.alerta.ui.modes.CiudadanoScreen
import com.visordatossig.alerta.ui.validador.ValidadorScreen
import com.visordatossig.alerta.ui.theme.BotonTema
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * Carcasa por rol: solo registra los destinos de los modos que la cuenta tiene según `GET /api/cuentas/yo`
 * (el servidor es la autoridad; la app solo decide qué mostrar). Con más de un modo aparece la barra para cambiar.
 * Una pantalla completa con barra propia (reporte, mis reportes, mis lugares) oculta la de la carcasa (L31).
 * S27: abre en el último modo elegido a mano por la cuenta si todavía tiene ese rol; si no, por prioridad de rol
 * (Cuadrilla, Validador, Administrador, Ciudadano). La primera vez que entra a Cuadrilla, un aviso corto lo explica.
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
    val context = LocalContext.current
    val preferences = remember { ModePreferences(SharedPreferencesStorage(context, ModePreferences.PREFS)) }
    val start = remember(cuenta.id, modes) { preferences.startMode(cuenta.id, modes) }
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
        val snackbar = remember { SnackbarHostState() }
        val showCuadrillaHint = remember(cuenta.id) { preferences.takeCuadrillaHint(cuenta.id, start, modes) }

        fun go(mode: Mode) {
            navController.navigate(mode.route) {
                popUpTo(navController.graph.findStartDestination().id) { saveState = true }
                launchSingleTop = true
                restoreState = true
            }
        }

        /** Cambio hecho a mano: se recuerda para la próxima vez que abra la app con esta cuenta. */
        fun switchTo(mode: Mode) {
            preferences.rememberManualChoice(cuenta.id, mode)
            go(mode)
        }

        LaunchedEffect(showCuadrillaHint) {
            if (showCuadrillaHint) snackbar.showSnackbar(ModePreferences.CUADRILLA_HINT, withDismissAction = true, duration = SnackbarDuration.Long)
        }

        // Aviso tocado: se va al modo que lo muestra; ese modo lo consume (o la carcasa, si solo abre una sección).
        val target by notifications.target.collectAsStateWithLifecycle()
        LaunchedEffect(target) {
            val pending = target ?: return@LaunchedEffect
            val navigation = notificationNavigation(pending, modes, current)
            navigation.navigateTo?.let(::go)
            if (navigation.consume) notifications.consume(pending)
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
                                otherModes = modes.filter { it != current },
                                onSwitchMode = ::switchTo,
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
                                onClick = { if (mode != current) switchTo(mode) },
                                icon = { Icon(mode.icon(), contentDescription = null) },
                                label = { Text(mode.label) },
                            )
                        }
                    }
                }
            },
            snackbarHost = { SnackbarHost(snackbar) },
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
 * Android 13+ (S28): al entrar con sesión, una sola vez por instalación y solo si la compilación tiene FCM, se explica
 * para qué sirven los avisos; recién con «Activar avisos» se pide `POST_NOTIFICATIONS`. «Ahora no» no vuelve a
 * preguntar: se activa desde «Avisos en este teléfono».
 */
@Composable
private fun NotificationPermissionRequest(push: PushRegistrar) {
    val context = LocalContext.current
    val prompt = remember { NotificationPermissionPrompt(SharedPreferencesStorage(context, ModePreferences.PREFS)) }
    var show by remember {
        mutableStateOf(prompt.shouldAsk(push.configured, Build.VERSION.SDK_INT, AlertaNotifications.permissionGranted(context)))
    }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { push.scheduleSync() }
    if (!show) return
    fun answer(allow: Boolean) {
        prompt.markAsked()
        show = false
        if (allow) launcher.launch(Manifest.permission.POST_NOTIFICATIONS)
    }
    AlertDialog(
        onDismissRequest = { answer(allow = false) },
        title = { Text(NotificationPermissionTexts.TITLE) },
        text = { Text(NotificationPermissionTexts.BODY) },
        confirmButton = { TextButton(onClick = { answer(allow = true) }) { Text(NotificationPermissionTexts.ALLOW) } },
        dismissButton = { TextButton(onClick = { answer(allow = false) }) { Text(NotificationPermissionTexts.LATER) } },
    )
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
    otherModes: List<Mode> = emptyList(),
    onSwitchMode: (Mode) -> Unit = {},
) {
    var open by remember { mutableStateOf(false) }
    val uri = LocalUriHandler.current
    IconButton(onClick = { open = true }) { Icon(Icons.Filled.AccountCircle, contentDescription = "Tu cuenta") }
    DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
        val who = listOfNotNull(cuenta.nombre, cuenta.email).distinct()
        who.forEach { line -> DropdownMenuItem(text = { Text(line) }, onClick = {}, enabled = false) }
        if (who.isNotEmpty()) HorizontalDivider()
        // S27: el cambio de modo también está en el menú (además de la barra inferior); se recuerda por cuenta.
        otherModes.forEach { mode ->
            DropdownMenuItem(
                text = { Text("Cambiar a ${mode.label}") },
                leadingIcon = { Icon(mode.icon(), contentDescription = null) },
                onClick = { open = false; onSwitchMode(mode) },
            )
        }
        if (otherModes.isNotEmpty()) HorizontalDivider()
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
