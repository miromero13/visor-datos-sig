package com.visordatossig.alerta.ui.modes

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Campaign
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.ui.RoadSign
import com.visordatossig.alerta.ui.theme.RutaSegura

/**
 * Modo Ciudadano (D7): base 03 Ruta segura —la pantalla empieza con «¿A dónde vas?» sobre el mapa— y el botón de
 * reporte rápido siempre visible de 01 Radar de calle. El reporte (PT-23) y la ruta segura (PT-24) llegan en las
 * tareas siguientes; por ahora ambos explican que todavía no están disponibles. Sin datos de demostración.
 */
@Composable
fun CiudadanoScreen(mapStyleUrl: String) {
    var pending by rememberSaveable { mutableStateOf<String?>(null) }
    Box(Modifier.fillMaxSize()) {
        AlertaMap(
            styleUrl = mapStyleUrl,
            modifier = Modifier.fillMaxSize(),
            attributionPadding = Modifier.padding(bottom = 0.dp),
        )
        RoadSign(Modifier.align(Alignment.TopCenter).padding(12.dp)) {
            Text("¿A dónde vas?", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold, color = RutaSegura.OnSign)
            Surface(
                shape = RoundedCornerShape(10.dp),
                color = RutaSegura.Card,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp)
                    .clickable(role = Role.Button, onClickLabel = "Elegir destino") { pending = ROUTE },
            ) {
                Row(Modifier.padding(horizontal = 12.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.Search, contentDescription = null, tint = RutaSegura.Muted)
                    Spacer(Modifier.width(8.dp))
                    Text("Elegí tu destino", color = RutaSegura.Muted, style = MaterialTheme.typography.bodyLarge)
                }
            }
        }
        ExtendedFloatingActionButton(
            onClick = { pending = REPORT },
            modifier = Modifier.align(Alignment.BottomEnd).padding(end = 16.dp, bottom = 36.dp).heightIn(min = 56.dp),
            containerColor = RutaSegura.Haz,
            contentColor = RutaSegura.OnSign,
            icon = { Icon(Icons.Filled.Campaign, contentDescription = null) },
            text = { Text("Reportar", style = MaterialTheme.typography.titleMedium) },
        )
        pending?.let { feature -> NotYetAvailableDialog(feature, onDismiss = { pending = null }) }
    }
}

private const val ROUTE = "Ruta segura"
private const val REPORT = "Reportá lo que pasa en tu calle"
