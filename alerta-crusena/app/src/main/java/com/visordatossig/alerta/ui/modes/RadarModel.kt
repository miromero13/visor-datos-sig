package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.map.PublicIncident
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.report.estadoCiudadano
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.RouteFormat
import kotlin.math.asin
import kotlin.math.cos
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

/** Alto del panel deslizable del radar (01: mínimo, mitad, completo). */
enum class SheetSize {
    Peek, Half, Full;

    fun next(): SheetSize = when (this) {
        Peek -> Half
        Half -> Full
        Full -> Peek
    }

    fun heightDp(fullDp: Float): Float = when (this) {
        Peek -> PEEK_DP
        Half -> minOf(HALF_DP, fullDp)
        Full -> fullDp
    }

    companion object {
        const val PEEK_DP = 132f
        const val HALF_DP = 340f

        /** Al soltar el panel, queda en el alto más cercano. */
        fun snap(heightDp: Float, fullDp: Float): SheetSize = entries.minBy { kotlin.math.abs(it.heightDp(fullDp) - heightDp) }
    }
}

/** Una fila del panel: un incidente validado de la vista, con la distancia al centro del mapa. */
data class RadarItem(
    val incident: PublicIncident,
    val titulo: String,
    val detalle: String,
    val distancia: String?,
    val distanciaM: Double?,
)

/** Panel «Incidentes validados» del radar (S22): lo que el mapa ya cargó de `GET /api/public/incidentes?bbox=`. */
object RadarModel {
    const val SIN_TIPO = "Incidente"

    fun items(incidents: List<PublicIncident>, center: LatLon?): List<RadarItem> {
        val rows = incidents.map { i ->
            val metros = center?.let { metersBetween(it, LatLon(i.lat, i.lon)) }
            RadarItem(i, i.tipo?.takeIf { it.isNotBlank() } ?: SIN_TIPO, detalle(i), metros?.let { "a ${distance(it)}" }, metros)
        }
        return if (center == null) rows else rows.sortedWith(compareBy<RadarItem> { it.distanciaM }.thenBy { it.titulo })
    }

    fun detalle(i: PublicIncident): String {
        val estado = i.derivadoA?.takeIf { it.isNotBlank() } ?: i.estado?.let { estadoCiudadano(it).titulo }?.takeIf { it.isNotBlank() }
        val vigencia = RouteFormat.dateTime(i.vigenteHasta)?.let { "vigente hasta $it" }
        return listOfNotNull(estado, vigencia).joinToString(" · ")
    }

    fun header(count: Int): String = when (count) {
        0 -> "Sin incidentes validados en esta zona"
        1 -> "1 incidente validado en esta zona"
        else -> "$count incidentes validados en esta zona"
    }

    const val EMPTY_TITLE = "No hay incidentes validados en esta zona."
    const val EMPTY_BODY =
        "Si ves una calle anegada o un canal desbordado, tocá «Reportar» (o mantenelo presionado para elegir el tipo). " +
            "Tu reporte se publica cuando una persona del equipo lo valida."

    /** «289 m» o «1,1 km». */
    fun distance(meters: Double): String = RouteFormat.distance(meters) ?: ""

    /** Distancia sobre la esfera (haversine, radio medio 6 371 km). */
    fun metersBetween(a: LatLon, b: LatLon): Double {
        val r = 6_371_000.0
        val dLat = Math.toRadians(b.lat - a.lat)
        val dLon = Math.toRadians(b.lon - a.lon)
        val h = sin(dLat / 2).pow(2) + cos(Math.toRadians(a.lat)) * cos(Math.toRadians(b.lat)) * sin(dLon / 2).pow(2)
        return 2 * r * asin(sqrt(h))
    }
}

/** Grupo del selector de «Reportar»: una categoría del catálogo con sus tipos. */
data class PickerSection(val categoria: String, val nombre: String, val tipos: List<TipoIncidente>)

data class PickerUi(
    val open: Boolean = false,
    val loading: Boolean = false,
    val sections: List<PickerSection> = emptyList(),
    val error: String? = null,
)

/** Mantener presionado «Reportar» abre el selector de tipos del catálogo real (`GET /api/public/tipos-incidente`). */
object ReportPicker {
    /** Tiempo de presión (01: 650 ms) que llena el anillo y abre el selector. */
    const val HOLD_MS = 650L
    const val TITLE = "¿Qué está pasando?"
    const val SUBTITLE = "Elegí el tipo. Después confirmás la ubicación y, si querés, sumás una foto."

    fun sections(catalog: CatalogoData?): List<PickerSection> =
        catalog?.categorias.orEmpty().filter { it.tipos.isNotEmpty() }.map { PickerSection(it.categoria, it.nombre, it.tipos) }
}
