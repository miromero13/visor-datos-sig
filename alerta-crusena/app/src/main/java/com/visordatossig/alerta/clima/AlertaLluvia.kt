package com.visordatossig.alerta.clima

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiCall
import com.visordatossig.alerta.route.RouteFormat
import kotlinx.serialization.Serializable
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import javax.inject.Inject

/**
 * `GET /api/public/clima/alerta` (backend/docs/alerta-lluvia.md, AlertaDtos.Publica). `SinDatos` y
 * `SinUmbralCalibrado` son estados honestos, no errores. La API no publica una serie por hora: la app no la dibuja.
 */
@Serializable
data class AlertaLluviaPublica(
    val idAlerta: Long? = null,
    val nivel: String,
    val alertaActiva: Boolean = false,
    val aplicaA: String? = null,
    val mensaje: String = "",
    val lluviaObservadaMm: Double? = null,
    val precipitacionMm: Double? = null,
    val precipitacionMaxHorariaMm: Double? = null,
    val umbralMm: Double? = null,
    val fuenteUmbral: String? = null,
    val fuente: String? = null,
    val fechaPronostico: String? = null,
    val vigenteDesde: String? = null,
    val vigenteHasta: String? = null,
    val desactualizado: Boolean = false,
    val atribucion: String? = null,
)

/** Lectura pública de la alerta de lluvia, por el cliente de la API de siempre. */
class ClimaRepository @Inject constructor(private val api: IncidentesApi) {
    suspend fun alerta(): ApiResult<AlertaLluviaPublica> = apiCall { api.alertaLluvia() }
}

/** Aviso de lluvia del radar: solo con una alerta vigente de nivel Amarilla, Naranja o Roja. */
data class RainBanner(
    val nivel: String,
    val titulo: String,
    val mensaje: String,
    /** «Lluvia observada: … · Pronóstico: … (máx. … por hora)», solo con las cifras que mandó la API. */
    val lluvia: String?,
    val umbral: String?,
    val fuente: String,
    val desactualizado: Boolean,
    val atribucion: String?,
)

object ClimaTextos {
    val ACTIVOS = listOf("Amarilla", "Naranja", "Roja")
    const val FUENTE_POR_DEFECTO = "Open-Meteo"
    const val DESACTUALIZADO = "Los datos de Open-Meteo pueden estar desactualizados."
    const val APLICA = "Aplica solo a anegamientos (Agua y drenaje)."

    fun titulo(nivel: String): String = when (nivel) {
        "Amarilla" -> "Alerta amarilla"
        "Naranja" -> "Alerta naranja"
        "Roja" -> "Alerta roja"
        "Normal" -> "Sin alerta"
        "SinDatos" -> "Sin datos"
        "SinUmbralCalibrado" -> "Sin umbral calibrado"
        else -> nivel
    }

    /** Milímetros con coma decimal y hasta un decimal, como en Bolivia («12,4 mm», «1.234,5 mm»). */
    fun mm(valor: Double): String {
        val symbols = DecimalFormatSymbols().apply {
            decimalSeparator = ','
            groupingSeparator = '.'
        }
        return DecimalFormat("#,##0.#", symbols).format(valor) + " mm"
    }

    fun lluvia(a: AlertaLluviaPublica): String? {
        val partes = buildList {
            a.lluviaObservadaMm?.let { add("Lluvia observada: ${mm(it)}") }
            a.precipitacionMm?.let { p ->
                add("Pronóstico: ${mm(p)}" + (a.precipitacionMaxHorariaMm?.let { " (máx. ${mm(it)} por hora)" } ?: ""))
            }
        }
        return partes.takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    fun umbral(a: AlertaLluviaPublica): String? =
        a.umbralMm?.let { u -> "Umbral: ${mm(u)}" + (a.fuenteUmbral?.takeIf { it.isNotBlank() }?.let { " · fuente: $it" } ?: "") }

    fun fuente(a: AlertaLluviaPublica): String {
        val fuente = a.fuente?.takeIf { it.isNotBlank() } ?: FUENTE_POR_DEFECTO
        return RouteFormat.dateTime(a.fechaPronostico)?.let { "Fuente: $fuente · pronóstico del $it (hora de Santa Cruz)" } ?: "Fuente: $fuente"
    }
}

fun rainBanner(a: AlertaLluviaPublica): RainBanner? {
    if (!a.alertaActiva || a.nivel !in ClimaTextos.ACTIVOS) return null
    return RainBanner(
        nivel = a.nivel,
        titulo = ClimaTextos.titulo(a.nivel),
        mensaje = a.mensaje,
        lluvia = ClimaTextos.lluvia(a),
        umbral = ClimaTextos.umbral(a),
        fuente = ClimaTextos.fuente(a),
        desactualizado = a.desactualizado,
        atribucion = a.atribucion?.takeIf { it.isNotBlank() },
    )
}
