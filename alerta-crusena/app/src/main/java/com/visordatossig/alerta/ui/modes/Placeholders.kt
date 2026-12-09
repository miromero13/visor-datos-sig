package com.visordatossig.alerta.ui.modes

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.visordatossig.alerta.config.AppConfig

object AdministradorCopy {
    const val TITLE = "Administración"
    const val BODY =
        "Los roles, las entidades responsables y la auditoría se administran en el panel web del equipo, con esta misma " +
            "cuenta de Google. Desde la app tenés la copia sin conexión y los demás modos de tu cuenta."
    const val OPEN_PANEL = "Abrir el panel del equipo"
}

/** Modo Administrador: la administración vive en el panel web (`https://alerta.devhooh.com/panel`, D22); acá se abre. */
@Composable
fun AdministradorScreen() {
    val uri = LocalUriHandler.current
    Column(
        Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
    ) {
        Text(AdministradorCopy.TITLE, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold)
        Text(AdministradorCopy.BODY, style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Button(onClick = { runCatching { uri.openUri(AppConfig.PANEL_URL) } }) { Text(AdministradorCopy.OPEN_PANEL) }
    }
}
