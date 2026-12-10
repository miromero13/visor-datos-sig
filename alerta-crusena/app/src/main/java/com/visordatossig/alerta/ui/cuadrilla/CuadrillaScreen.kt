package com.visordatossig.alerta.ui.cuadrilla

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.cuadrilla.ModoCuadrilla

/**
 * Modo Cuadrilla (S22, T45c): un solo diseño sobre el tema de la app (claro «Turno», oscuro «Radar»/«Manos libres»)
 * con dos modos que la cuadrilla elige y quedan guardados:
 * - **Turno en una pantalla** (02): mapa del turno a pantalla completa con las órdenes propias, hoja «Órdenes de hoy»,
 *   hoja de la orden, evidencia y resultado en la misma hoja, «Mantener para cerrar» y pila de envíos.
 * - **Manos libres** (03): los mismos datos y pasos con objetivos enormes, una orden por vez, estado de un vistazo y
 *   vibración en las acciones clave.
 * Las pantallas propias (orden, ejecución, envíos) llevan su barra con el [com.visordatossig.alerta.ui.theme.BotonTema];
 * la lista usa la barra de la app, que también lo tiene.
 */
@Composable
fun CuadrillaScreen(
    mapStyleUrl: String,
    onOwnsTopBar: (Boolean) -> Unit = {},
    viewModel: CuadrillaViewModel = hiltViewModel(),
) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val ownsTopBar by rememberUpdatedState(onOwnsTopBar)
    LaunchedEffect(ui.pane) { ownsTopBar(ui.pane.ownsTopBar) }
    DisposableEffect(Unit) { onDispose { ownsTopBar(false) } }

    val manosLibres = ui.modo == ModoCuadrilla.ManosLibres
    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        when (ui.pane) {
            CuadrillaPane.Orders ->
                if (manosLibres) ManosLibresOrdenes(ui, viewModel) else TurnoOrdenes(mapStyleUrl, ui, viewModel)
            CuadrillaPane.Detail -> {
                BackHandler(onBack = viewModel::backToOrders)
                ui.detail?.let {
                    if (manosLibres) ManosLibresOrden(mapStyleUrl, it, viewModel) else TurnoOrden(mapStyleUrl, it, viewModel)
                }
            }
            CuadrillaPane.Execute -> {
                BackHandler(onBack = viewModel::backToDetail)
                ui.execution?.let {
                    if (manosLibres) ManosLibresEjecucion(it, viewModel) else TurnoEjecucion(mapStyleUrl, it, viewModel)
                }
            }
            CuadrillaPane.Queue -> {
                BackHandler(onBack = viewModel::backToOrders)
                ColaDeEnvios(ui, viewModel)
            }
        }
    }
}
