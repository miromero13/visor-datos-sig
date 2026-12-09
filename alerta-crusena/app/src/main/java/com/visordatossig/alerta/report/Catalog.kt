package com.visordatossig.alerta.report

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.AvisoSeguridad
import com.visordatossig.alerta.network.CatalogoData
import com.visordatossig.alerta.network.CategoriaIncidente
import com.visordatossig.alerta.network.Derivacion
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.NumeroEmergencia
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.network.apiCall
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** Catálogo de tipos (`GET /api/public/tipos-incidente`, plan §3.1). Se guarda en memoria después de la primera lectura. */
class CatalogRepository(private val api: IncidentesApi) {
    private val mutex = Mutex()
    @Volatile private var cached: CatalogoData? = null

    suspend fun load(refresh: Boolean = false): ApiResult<CatalogoData> = mutex.withLock {
        cached?.takeIf { !refresh }?.let { return@withLock ApiResult.Ok(it) }
        val result = apiCall { api.tipos() }
        if (result is ApiResult.Ok) cached = result.data
        result
    }
}

const val CATEGORIA_RIESGO = "Riesgo"

/**
 * Aviso de seguridad de la categoría Riesgo (§3.1, V28). [numbers] solo trae números que la API marcó verificados
 * (P13); la app nunca agrega números propios. Sin verificar, [numbers] queda vacío y se avisa que están pendientes.
 */
data class SafetyNotice(val text: String, val numbers: List<NumeroEmergencia>, val numbersPending: Boolean)

object SafetyMessages {
    /** Copia propuesta del plan (§3.1), por si la API no manda el texto. */
    const val DEFAULT_TEXT = "Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá."
    const val NUMBERS_PENDING = "Los números de emergencia se van a mostrar acá cuando estén verificados con una fuente oficial."
}

fun safetyNoticeFor(categoria: CategoriaIncidente, tipo: TipoIncidente?, aviso: AvisoSeguridad?): SafetyNotice? {
    val shows = categoria.categoria == CATEGORIA_RIESGO || tipo?.muestraAvisoSeguridad == true
    if (!shows) return null
    val verified = aviso?.numerosVerificados == true
    val numbers = if (verified) aviso!!.numerosEmergencia.filter { !it.numero.isNullOrBlank() } else emptyList()
    return SafetyNotice(
        text = aviso?.texto?.takeIf { it.isNotBlank() } ?: SafetyMessages.DEFAULT_TEXT,
        numbers = numbers,
        numbersPending = numbers.isEmpty(),
    )
}

/** Estado de un reporte propio, contado para quien lo hizo (voseo). */
data class EstadoCiudadano(val titulo: String, val detalle: String)

fun estadoCiudadano(estado: String, derivadoA: Derivacion? = null): EstadoCiudadano = when (estado) {
    "Pendiente" -> EstadoCiudadano("Pendiente", "Tu reporte lo revisa una persona antes de publicarse.")
    "Validado" -> EstadoCiudadano("Validado", "Confirmado. Ya figura en el mapa.")
    "Derivado" -> EstadoCiudadano(
        derivadoA?.etiqueta ?: derivadoA?.nombre?.let { "Derivado a $it" } ?: "Derivado",
        if (derivadoA?.canalOficialUrl != null || derivadoA?.canalOficialTexto != null) "Mirá su canal oficial." else "Lo atiende la entidad responsable.",
    )
    "Resuelto" -> EstadoCiudadano("Resuelto", "Una cuadrilla o una persona del equipo lo marcó como resuelto.")
    "Expirado" -> EstadoCiudadano("Venció", "Venció su vigencia y dejó de mostrarse en el mapa.")
    "Rechazado" -> EstadoCiudadano("No se publicó", "Una persona del equipo lo revisó y no lo publicó.")
    "Fusionado" -> EstadoCiudadano("Fusionado", "Se unió a otro reporte del mismo incidente.")
    else -> EstadoCiudadano(estado, "")
}
