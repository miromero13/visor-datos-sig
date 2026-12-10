package com.visordatossig.alerta.ui.theme

import androidx.compose.foundation.layout.sizeIn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.DarkMode
import androidx.compose.material.icons.filled.LightMode
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp

object BotonTemaTextos {
    fun descripcion(oscuro: Boolean): String = if (oscuro) "Cambiar a modo claro" else "Cambiar a modo oscuro"
}

/** Sol en el modo oscuro (pasa a claro), luna en el claro (pasa a oscuro). Usa el tema de [AlertaTheme]. */
@Composable
fun BotonTema(modifier: Modifier = Modifier, tint: Color = LocalContentColor.current) {
    val control = LocalTemaControl.current
    IconButton(onClick = control.alternar, modifier = modifier.sizeIn(minWidth = 48.dp, minHeight = 48.dp)) {
        Icon(
            if (control.oscuro) Icons.Filled.LightMode else Icons.Filled.DarkMode,
            contentDescription = BotonTemaTextos.descripcion(control.oscuro),
            tint = tint,
        )
    }
}
