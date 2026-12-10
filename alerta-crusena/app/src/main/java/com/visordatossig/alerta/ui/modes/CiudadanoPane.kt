package com.visordatossig.alerta.ui.modes

/**
 * Pantallas del modo Ciudadano. [ownsTopBar]: la pantalla trae su propia barra superior y la carcasa oculta la suya
 * (L31: antes el reporte mostraba dos barras).
 */
enum class CiudadanoPane(val ownsTopBar: Boolean) {
    Map(false),
    Report(true),
    MyReports(true),
    /** «Mis lugares»: lista y alta (con su propio mapa) en la misma pantalla. */
    Places(true),
}

/** La carcasa oculta su barra (y su botón de tema) cuando la pantalla o la búsqueda de destino traen la propia. */
fun shellTopBarHidden(pane: CiudadanoPane, searchOpen: Boolean): Boolean =
    pane.ownsTopBar || (pane == CiudadanoPane.Map && searchOpen)
