package com.visordatossig.alerta.ui.cuadrilla

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.LocationOff
import androidx.compose.material.icons.filled.MyLocation
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.visordatossig.alerta.turno.TurnoMensajes
import com.visordatossig.alerta.turno.TurnoService
import com.visordatossig.alerta.turno.TurnoTextos
import com.visordatossig.alerta.ui.theme.LocalAlertaColors

/**
 * Tarjeta del turno con GPS (S29, D1) en «Turno en una pantalla» ([grande] = false) y «Manos libres» ([grande] = true):
 * estado del turno, «Iniciar turno» (primero la explicación; después ubicación precisa y, en Android 13+, notificaciones)
 * y «Terminar turno». Nunca pide la ubicación en segundo plano.
 */
@Composable
internal fun TarjetaTurno(grande: Boolean, modifier: Modifier = Modifier, viewModel: TurnoViewModel = hiltViewModel()) {
    val ui by viewModel.ui.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val cs = MaterialTheme.colorScheme
    val c = LocalAlertaColors.current

    val permisos = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        viewModel.permisosResueltos(result[Manifest.permission.ACCESS_FINE_LOCATION] == true || TurnoService.tienePermisoPreciso(context))
    }
    val pedirPermisos = {
        val faltan = buildList {
            if (!TurnoService.tienePermisoPreciso(context)) {
                add(Manifest.permission.ACCESS_FINE_LOCATION)
                add(Manifest.permission.ACCESS_COARSE_LOCATION)
            }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
            ) {
                add(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
        if (faltan.isEmpty()) viewModel.permisosResueltos(true) else permisos.launch(faltan.toTypedArray())
    }

    if (ui.explicacion) {
        ExplicacionTurno(grande, onConfirmar = pedirPermisos, onCancelar = viewModel::cancelarExplicacion)
    }

    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        ui.mensaje?.let { mensaje ->
            val noInicio = mensaje == TurnoMensajes.SIN_PERMISO || mensaje == TurnoMensajes.SIN_ROL_INICIO
            val error = noInicio || ui.estado.sesionVencida || mensaje == TurnoMensajes.SIN_ROL
            Aviso(
                tipo = if (error) TipoAviso.Error else TipoAviso.Info,
                titulo = if (noInicio) "No se inició el turno" else "Turno terminado",
                texto = mensaje,
                grande = grande,
                onCerrar = viewModel::cerrarMensaje,
            )
        }
        val activo = ui.estado.activo
        Surface(
            color = if (activo) c.acentoSuave else cs.surfaceContainerLow,
            shape = if (grande) Medidas.Grande else Medidas.Ficha,
            border = BorderStroke(if (grande) 2.dp else 1.dp, if (activo) cs.primary else cs.outlineVariant),
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(Modifier.padding(if (grande) 18.dp else 14.dp), verticalArrangement = Arrangement.spacedBy(if (grande) 14.dp else 10.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Icon(
                        if (activo) Icons.Filled.MyLocation else Icons.Filled.LocationOff,
                        contentDescription = null,
                        tint = if (activo) cs.primary else cs.onSurfaceVariant,
                        modifier = Modifier.size(if (grande) 36.dp else 24.dp),
                    )
                    Column(Modifier.weight(1f).semantics { liveRegion = LiveRegionMode.Polite }) {
                        Text(
                            TurnoTextos.titulo(ui.estado),
                            fontWeight = FontWeight.ExtraBold,
                            fontSize = if (grande) 21.sp else 16.sp,
                            modifier = Modifier.semantics { heading() },
                        )
                        Text(
                            TurnoTextos.detalle(ui.estado),
                            color = cs.onSurfaceVariant,
                            fontSize = if (grande) 17.sp else 13.sp,
                            lineHeight = if (grande) 22.sp else 17.sp,
                        )
                    }
                }
                Button(
                    onClick = if (activo) viewModel::terminar else viewModel::pedirInicio,
                    modifier = Modifier.fillMaxWidth().heightIn(min = if (grande) Medidas.BotonGrande else Medidas.BotonTurno),
                    shape = if (grande) Medidas.Grande else Medidas.Pildora,
                    colors = if (activo) {
                        ButtonDefaults.buttonColors(containerColor = cs.error, contentColor = cs.onError)
                    } else {
                        ButtonDefaults.buttonColors()
                    },
                ) {
                    Text(
                        if (activo) TurnoTextos.TERMINAR else TurnoTextos.INICIAR,
                        fontWeight = FontWeight.ExtraBold,
                        fontSize = if (grande) 21.sp else 16.sp,
                    )
                }
            }
        }
    }
}

/** Explicación previa: qué se comparte, con quién y cuándo. Recién con «Entendido» se piden los permisos. */
@Composable
private fun ExplicacionTurno(grande: Boolean, onConfirmar: () -> Unit, onCancelar: () -> Unit) {
    val tamano = if (grande) 18.sp else 15.sp
    val interlineado = if (grande) 24.sp else 20.sp
    AlertDialog(
        onDismissRequest = onCancelar,
        icon = { Icon(Icons.Filled.MyLocation, contentDescription = null) },
        title = { Text(TurnoTextos.EXPLICACION_TITULO, fontWeight = FontWeight.ExtraBold) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                listOf(
                    TurnoTextos.EXPLICACION_QUE,
                    TurnoTextos.EXPLICACION_QUIEN,
                    TurnoTextos.EXPLICACION_CUANDO,
                    TurnoTextos.EXPLICACION_PERMISOS,
                ).forEach { Text(it, fontSize = tamano, lineHeight = interlineado) }
            }
        },
        confirmButton = {
            Button(onClick = onConfirmar, modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp)) {
                Text(TurnoTextos.EXPLICACION_CONFIRMAR, fontWeight = FontWeight.ExtraBold, fontSize = tamano)
            }
        },
        dismissButton = {
            TextButton(onClick = onCancelar, modifier = Modifier.heightIn(min = if (grande) 64.dp else 48.dp)) {
                Text(TurnoTextos.EXPLICACION_CANCELAR, fontSize = tamano)
            }
        },
    )
}
