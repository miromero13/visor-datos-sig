package com.visordatossig.alerta.ui.modes

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp

/** Solo para el modo que llega en tareas siguientes: Administrador. */
const val NOT_YET_AVAILABLE = "Todavía no está disponible en esta versión de la app."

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
