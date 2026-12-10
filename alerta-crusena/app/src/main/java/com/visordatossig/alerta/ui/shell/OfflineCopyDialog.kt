package com.visordatossig.alerta.ui.shell

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.offline.OfflineCopyTexts
import com.visordatossig.alerta.offline.OfflineCopyViewModel
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * «Copia sin conexión» (toda cuenta con sesión, D43 y S32): versión del grafo, fecha OSM, hora de las restricciones, tamaño y horas de
 * descarga, con «Actualizar ahora».
 */
@Composable
fun OfflineCopyDialog(onDismiss: () -> Unit, viewModel: OfflineCopyViewModel = hiltViewModel()) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val status = OfflineCopyTexts.status(state)
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(OfflineCopyTexts.MENU) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(status.title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                status.lines.forEach { Text(it) }
                Text(OfflineCopyTexts.EXPLANATION, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
                OutlinedButton(onClick = { viewModel.refreshNow() }, enabled = !state.running) { Text(OfflineCopyTexts.REFRESH) }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Cerrar") } },
    )
}
