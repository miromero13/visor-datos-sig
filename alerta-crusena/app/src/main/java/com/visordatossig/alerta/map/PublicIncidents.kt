package com.visordatossig.alerta.map

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.apiCall
import java.util.Locale

/** Caja WGS 84 de la vista del mapa. */
data class BBox(val minLon: Double, val minLat: Double, val maxLon: Double, val maxLat: Double) {
    /** `minLon,minLat,maxLon,maxLat`, con punto decimal. */
    fun query(): String = String.format(Locale.ROOT, "%.6f,%.6f,%.6f,%.6f", minLon, minLat, maxLon, maxLat)

    val isValid: Boolean
        get() = minLon in -180.0..180.0 && maxLon in -180.0..180.0 && minLat in -90.0..90.0 && maxLat in -90.0..90.0 &&
            minLon < maxLon && minLat < maxLat
}

/** Un incidente validado o derivado del mapa público (sin foto, cuenta, descripción ni código, D24). */
data class PublicIncident(
    val id: String,
    val lat: Double,
    val lon: Double,
    val tipo: String?,
    val categoria: String?,
    val estado: String?,
    val derivadoA: String?,
    val vigenteHasta: String?,
)

/** `GET /api/public/incidentes?bbox=` (PT-43/PT-50): solo lo validado y vigente. */
class PublicIncidentsRepository(private val api: IncidentesApi) {
    suspend fun load(bbox: BBox): ApiResult<List<PublicIncident>> {
        if (!bbox.isValid) return ApiResult.Ok(emptyList())
        return when (val r = apiCall { api.publicos(bbox.query()) }) {
            is ApiResult.Ok -> ApiResult.Ok(
                r.data.features.mapIndexedNotNull { index, f ->
                    val c = f.geometry.coordinates
                    if (c.size < 2) null
                    else PublicIncident(
                        id = f.id ?: "incidente-$index",
                        lat = c[1],
                        lon = c[0],
                        tipo = f.properties.tipo,
                        categoria = f.properties.categoria,
                        estado = f.properties.estado,
                        derivadoA = f.properties.derivadoA?.etiqueta,
                        vigenteHasta = f.properties.vigenteHasta,
                    )
                }
            )
            is ApiResult.Problem -> r
            is ApiResult.Network -> r
        }
    }
}
