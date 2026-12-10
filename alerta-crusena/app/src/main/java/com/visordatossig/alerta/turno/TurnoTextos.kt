package com.visordatossig.alerta.turno

import java.time.ZoneId
import java.time.format.DateTimeFormatter

/** Textos del turno en voseo (tarjeta de Turno y Manos libres, explicación previa y notificación). */
object TurnoTextos {
    const val INICIAR = "Iniciar turno"
    const val TERMINAR = "Terminar turno"
    const val NOTIFICACION_TITULO = "Compartiendo ubicación del turno"
    const val NOTIFICACION_TEXTO = "El equipo de la Sala ve tu posición hasta que termines el turno."
    const val CANAL_NOMBRE = "Turno de cuadrilla"
    const val CANAL_DESCRIPCION = "Aviso fijo mientras compartís tu ubicación durante el turno."

    const val EXPLICACION_TITULO = "Antes de iniciar el turno"
    const val EXPLICACION_QUE =
        "Qué compartimos: tu ubicación (posición, precisión, rumbo y velocidad) cada 15 segundos y cuántas ejecuciones " +
            "tenés guardadas sin enviar."
    const val EXPLICACION_QUIEN =
        "Con quién: solo con el equipo de la Sala de situación de Alerta Cruceña (validadores y administración)."
    const val EXPLICACION_CUANDO =
        "Cuándo: solo durante el turno, también con la pantalla apagada. Mientras dure vas a ver la notificación " +
            "«$NOTIFICACION_TITULO». Al tocar «$TERMINAR», acá o en la notificación, dejamos de compartirla."
    const val EXPLICACION_PERMISOS =
        "Te vamos a pedir la ubicación precisa y, en Android 13 o más, permiso para mostrar la notificación del turno."
    const val EXPLICACION_CONFIRMAR = "Entendido, iniciar turno"
    const val EXPLICACION_CANCELAR = "Ahora no"

    fun titulo(estado: TurnoEstado): String =
        if (estado.activo) "Turno activo · compartiendo ubicación" else "Turno sin iniciar"

    fun detalle(estado: TurnoEstado, zona: ZoneId = ZoneId.systemDefault()): String = when {
        !estado.activo -> "Iniciá el turno para que la Sala vea dónde está tu cuadrilla."
        estado.sinConexion -> "Sin conexión: enviamos tu última posición al volver la señal."
        estado.esperandoUbicacion || estado.ultimoEnvio == null -> "Buscando tu ubicación…"
        else -> "Última posición enviada a las ${HORA.withZone(zona).format(estado.ultimoEnvio)}."
    }

    private val HORA: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm")
}
