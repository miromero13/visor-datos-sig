package com.visordatossig.alerta.ui.shell

import android.Manifest
import android.content.Intent
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.push.AlertaNotifications
import com.visordatossig.alerta.push.PushMessages
import com.visordatossig.alerta.push.PushSettingsViewModel
import com.visordatossig.alerta.push.pushStatus
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * «Avisos en este teléfono»: estado de los avisos push y, para el rol Validador, el aviso de cada reporte pendiente
 * (PT-47, por dispositivo). Sin app/google-services.json dice «Avisos push no configurados».
 */
@Composable
fun PushSettingsDialog(isValidador: Boolean, onDismiss: () -> Unit, viewModel: PushSettingsViewModel = hiltViewModel()) {
    val context = LocalContext.current
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val device by viewModel.device.collectAsStateWithLifecycle()
    var allowed by remember { mutableStateOf(AlertaNotifications.enabled(context)) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        allowed = AlertaNotifications.enabled(context)
        if (allowed) viewModel.retry()
    }
    val status = pushStatus(viewModel.configured, allowed, device)

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Avisos en este teléfono") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(status.title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Text(status.detail)
                if (viewModel.configured && !allowed) {
                    OutlinedButton(onClick = {
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU && !AlertaNotifications.permissionGranted(context)) {
                            permission.launch(Manifest.permission.POST_NOTIFICATIONS)
                        } else {
                            context.startActivity(
                                Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
                            )
                        }
                    }) { Text("Activar notificaciones") }
                }
                if (status.canChange && device == null) {
                    OutlinedButton(onClick = viewModel::retry, enabled = !ui.working) { Text("Volver a intentar el registro") }
                }
                if (isValidador && status.canChange) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text(PushMessages.PENDIENTES_LABEL, fontWeight = FontWeight.SemiBold)
                            Text(PushMessages.PENDIENTES_DETAIL, style = MaterialTheme.typography.bodySmall, color = RutaSegura.Muted)
                        }
                        Switch(
                            checked = device?.avisosPendientes == true,
                            onCheckedChange = viewModel::setAvisosPendientes,
                            enabled = !ui.working,
                        )
                    }
                }
                ui.message?.let { Text(it, color = RutaSegura.Muted) }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Cerrar") } },
    )
}
