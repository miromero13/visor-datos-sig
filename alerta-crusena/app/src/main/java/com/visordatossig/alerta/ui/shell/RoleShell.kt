package com.visordatossig.alerta.ui.shell

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.FactCheck
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.AdminPanelSettings
import androidx.compose.material.icons.filled.Construction
import androidx.compose.material.icons.filled.Map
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
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.visordatossig.alerta.network.Cuenta
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.defaultMode
import com.visordatossig.alerta.ui.modes.AdministradorPlaceholder
import com.visordatossig.alerta.ui.modes.CiudadanoScreen
import com.visordatossig.alerta.ui.modes.CuadrillaPlaceholder
import com.visordatossig.alerta.ui.modes.ValidadorPlaceholder
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * Carcasa por rol: solo registra los destinos de los modos que la cuenta tiene según `GET /api/cuentas/yo`
 * (el servidor es la autoridad; la app solo decide qué mostrar). Con más de un modo aparece la barra para cambiar.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun RoleShell(cuenta: Cuenta, modes: List<Mode>, notice: String?, mapStyleUrl: String, onSignOut: () -> Unit) {
    val start = defaultMode(modes)
    if (start == null) {
        NoRoleScreen(onSignOut)
        return
    }
    key(modes) {
        val navController = rememberNavController()
        val backStack by navController.currentBackStackEntryAsState()
        val current = modes.firstOrNull { it.route == backStack?.destination?.route } ?: start
        Scaffold(
            topBar = {
                TopAppBar(
                    title = { Text(current.label) },
                    colors = TopAppBarDefaults.topAppBarColors(
                        containerColor = RutaSegura.Sign,
                        titleContentColor = RutaSegura.OnSign,
                        actionIconContentColor = RutaSegura.OnSign,
                    ),
                    actions = { AccountMenu(cuenta, onSignOut) },
                )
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
            Column(Modifier.fillMaxSize().padding(padding)) {
                if (notice != null) {
                    Surface(color = RutaSegura.Warn, modifier = Modifier.fillMaxWidth()) {
                        Text(notice, color = RutaSegura.OnWarn, modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp))
                    }
                }
                NavHost(navController, startDestination = start.route, modifier = Modifier.fillMaxSize()) {
                    modes.forEach { mode ->
                        composable(mode.route) {
                            when (mode) {
                                Mode.Ciudadano -> CiudadanoScreen(mapStyleUrl)
                                Mode.Validador -> ValidadorPlaceholder()
                                Mode.Cuadrilla -> CuadrillaPlaceholder()
                                Mode.Administrador -> AdministradorPlaceholder()
                            }
                        }
                    }
                }
            }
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
private fun AccountMenu(cuenta: Cuenta, onSignOut: () -> Unit) {
    var open by remember { mutableStateOf(false) }
    IconButton(onClick = { open = true }) { Icon(Icons.Filled.AccountCircle, contentDescription = "Tu cuenta") }
    DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
        val who = listOfNotNull(cuenta.nombre, cuenta.email).distinct()
        who.forEach { line -> DropdownMenuItem(text = { Text(line) }, onClick = {}, enabled = false) }
        if (who.isNotEmpty()) HorizontalDivider()
        DropdownMenuItem(text = { Text("Cerrar sesión") }, onClick = { open = false; onSignOut() })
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
