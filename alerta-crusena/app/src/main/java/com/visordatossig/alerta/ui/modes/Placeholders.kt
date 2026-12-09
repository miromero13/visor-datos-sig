package com.visordatossig.alerta.ui.modes

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.visordatossig.alerta.ui.theme.MisionTheme
import com.visordatossig.alerta.ui.theme.ModoMision

const val NOT_YET_AVAILABLE = "Todavía no está disponible en esta versión de la app."

@Composable
fun NotYetAvailableDialog(title: String, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        confirmButton = { TextButton(onClick = onDismiss) { Text("Entendido") } },
        title = { Text(title) },
        text = { Text(NOT_YET_AVAILABLE) },
    )
}

/** Modo Validador (PT-25): pendientes cercanos con foto y validación rápida. Marcador hasta esa tarea. */
@Composable
fun ValidadorPlaceholder() = ModePlaceholder(
    title = "Pendientes cercanos",
    body = "Acá vas a validar los reportes cercanos con su foto y el tramo sugerido. $NOT_YET_AVAILABLE",
)

/** Modo Administrador: asignación de roles y auditoría (la edición completa vive en el panel web). Marcador. */
@Composable
fun AdministradorPlaceholder() = ModePlaceholder(
    title = "Administración",
    body = "La asignación de roles y la auditoría se hacen desde el panel web del equipo. En la app: $NOT_YET_AVAILABLE",
)

@Composable
private fun ModePlaceholder(title: String, body: String) {
    Column(
        Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
    ) {
        Text(title, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold)
        Text(body, style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/**
 * Modo Cuadrilla (D7, Etapa 7): dirección 01 Modo misión —alto contraste, botones de más de 60 dp— con el modo de
 * botones grandes de 03 Manos libres como opción. Marcador hasta PT-27: no muestra órdenes inventadas.
 */
@Composable
fun CuadrillaPlaceholder() {
    var bigButtons by rememberSaveable { mutableStateOf(false) }
    MisionTheme {
        Column(
            Modifier.fillMaxSize().background(ModoMision.Bg).padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            Text(
                "Modo misión",
                style = MaterialTheme.typography.headlineMedium,
                fontWeight = FontWeight.Bold,
                color = ModoMision.Text,
            )
            Surface(color = ModoMision.Surface, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
                Text(
                    "Tus órdenes de trabajo van a aparecer acá, con ruta segura y lista de pasos. $NOT_YET_AVAILABLE",
                    color = ModoMision.Muted,
                    fontSize = if (bigButtons) 24.sp else 16.sp,
                    lineHeight = if (bigButtons) 32.sp else 22.sp,
                    modifier = Modifier.padding(16.dp),
                )
            }
            Row(
                Modifier.fillMaxWidth().heightIn(min = 60.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text("Botones grandes (manos libres)", color = ModoMision.Text, style = MaterialTheme.typography.titleMedium)
                Switch(checked = bigButtons, onCheckedChange = { bigButtons = it })
            }
            Button(
                onClick = {},
                enabled = false,
                modifier = Modifier.fillMaxWidth().heightIn(min = if (bigButtons) 120.dp else 64.dp),
                shape = RoundedCornerShape(if (bigButtons) 28.dp else 12.dp),
                colors = ButtonDefaults.buttonColors(containerColor = ModoMision.Accent, contentColor = ModoMision.OnAccent),
            ) {
                Text("Siguiente orden", fontSize = if (bigButtons) 34.sp else 20.sp, fontWeight = FontWeight.Bold)
            }
        }
    }
}
