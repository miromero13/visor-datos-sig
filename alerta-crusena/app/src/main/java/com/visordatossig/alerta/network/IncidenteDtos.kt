package com.visordatossig.alerta.network

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

// Formas reales de backend/docs/incidentes.md y backend/docs/ruteo.md (IncidenteEndpoints, RuteoEndpoints).
// La API envuelve todo en { data, meta }; los campos desconocidos se ignoran (ApiJson).

/** `GET /api/public/tipos-incidente`. */
@Serializable
data class CatalogoData(
    val categorias: List<CategoriaIncidente> = emptyList(),
    val avisoSeguridad: AvisoSeguridad? = null,
)

@Serializable
data class CategoriaIncidente(val categoria: String, val nombre: String, val tipos: List<TipoIncidente> = emptyList())

@Serializable
data class TipoIncidente(
    val idTipo: Int,
    val codigo: String? = null,
    val nombre: String,
    val restriccionRuteo: String? = null,
    val vigenciaPorDefectoHoras: Int? = null,
    val vigenciaHastaResolver: Boolean = false,
    val muestraAvisoSeguridad: Boolean = false,
)

/** Los números de emergencia se publican solo verificados (P13); la app nunca agrega números propios. */
@Serializable
data class AvisoSeguridad(
    val texto: String? = null,
    val numerosEmergencia: List<NumeroEmergencia> = emptyList(),
    val numerosVerificados: Boolean = false,
)

@Serializable
data class NumeroEmergencia(val nombre: String? = null, val numero: String? = null)

/** 201 de `POST /api/incidentes`. */
@Serializable
data class ReporteCreado(
    val id: String,
    val codigoSeguimiento: String,
    val estado: String,
    val idTipo: Int? = null,
    val tipo: String? = null,
    val categoria: String? = null,
    val fechaReporte: String? = null,
    val tieneFoto: Boolean = false,
)

@Serializable
data class Derivacion(
    val idEntidad: Int? = null,
    val nombre: String? = null,
    val etiqueta: String? = null,
    val canalOficialUrl: String? = null,
    val canalOficialTexto: String? = null,
    val verificado: Boolean = false,
)

/** Un reporte propio (`GET /api/incidentes/mios`). */
@Serializable
data class ReportePropio(
    val id: String,
    val codigoSeguimiento: String,
    val idTipo: Int? = null,
    val tipo: String? = null,
    val categoria: String? = null,
    val estado: String,
    val lat: Double? = null,
    val lon: Double? = null,
    val descripcion: String? = null,
    val tieneFoto: Boolean = false,
    val fechaReporte: String? = null,
    val vigenteHasta: String? = null,
    val derivadoA: Derivacion? = null,
)

@Serializable
data class ItemsData<T>(val items: List<T> = emptyList())

/** `GET /api/public/incidentes?bbox=`: GeoJSON sin foto, cuenta, descripción ni código (D24). */
@Serializable
data class FeatureCollectionPublica(val type: String = "FeatureCollection", val features: List<FeaturePublica> = emptyList())

@Serializable
data class FeaturePublica(val id: String? = null, val geometry: PuntoGeoJson, val properties: PropiedadesPublicas)

@Serializable
data class PuntoGeoJson(val type: String = "Point", val coordinates: List<Double> = emptyList())

@Serializable
data class PropiedadesPublicas(
    val idTipo: Int? = null,
    val tipo: String? = null,
    val categoria: String? = null,
    val estado: String? = null,
    val fechaValidacion: String? = null,
    val vigenteHasta: String? = null,
    val derivadoA: Derivacion? = null,
)

/** Un incidente para el equipo (`IncidenteDtos.Equipo`): nunca trae la cuenta que reportó (§14.1). */
@Serializable
data class IncidenteEquipo(
    val id: String,
    val codigoSeguimiento: String,
    val idTipo: Int,
    val tipo: String? = null,
    val categoria: String? = null,
    val restriccionRuteo: String? = null,
    val estado: String,
    val lat: Double,
    val lon: Double,
    val descripcion: String? = null,
    val origen: String? = null,
    val tieneFoto: Boolean = false,
    val fotoUrl: String? = null,
    val fechaReporte: String? = null,
    val fechaValidacion: String? = null,
    val vigenteHasta: String? = null,
    val derivadoA: Derivacion? = null,
    val idIncidenteFusion: String? = null,
)

/** `GET /api/incidentes`. */
@Serializable
data class BandejaData(
    val items: List<IncidenteEquipo> = emptyList(),
    val total: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
    val restriccionesSinRemapear: Int? = null,
)

@Serializable
data class SugerenciaFusion(val id: String, val codigoSeguimiento: String, val distanciaM: Double, val fechaReporte: String? = null)

/** `GET /api/incidentes/{id}`. */
@Serializable
data class DetalleIncidenteData(
    val incidente: IncidenteEquipo,
    val tramosSugeridos: List<Long> = emptyList(),
    val sugerenciaFusion: SugerenciaFusion? = null,
)

/** Respuesta de validar, derivar, rechazar, fusionar y resolver. */
@Serializable
data class AccionIncidenteData(val incidente: IncidenteEquipo)

/** Solo los campos no nulos viajan (ApiJson `explicitNulls = false`): sin nada, la API usa la vigencia del tipo (D31). */
@Serializable
data class ValidarRequest(val idTipo: Int? = null, val vigenciaHoras: Double? = null, val hastaResolver: Boolean? = null)

@Serializable
data class DerivarRequest(val idEntidad: Int)

@Serializable
data class RechazarRequest(val motivo: String? = null)

@Serializable
data class FusionarRequest(val idIncidenteDestino: String)

@Serializable
data class EntidadResponsable(
    val idEntidad: Int,
    val nombre: String,
    val canalOficialUrl: String? = null,
    val canalOficialTexto: String? = null,
    val verificado: Boolean = false,
    val activa: Boolean = true,
)

/** `POST /api/rutas` (backend/docs/ruteo.md): `osrm` es la polilínea de OSRM; sin ella la API calcula con el grafo. */
@Serializable
data class RutaRequest(
    val origen: PuntoLatLon,
    val destino: PuntoLatLon,
    val osrm: String? = null,
    val osrmPrecision: Int? = null,
    val canal: String = "App",
    val preferirGrafo: Boolean? = null,
)

@Serializable
data class PuntoLatLon(val lat: Double, val lon: Double)

@Serializable
data class RutaData(
    val motor: String,
    val resultado: String,
    val fechaInstantaneaOsm: String? = null,
    val ruta: RutaGrafo? = null,
    val sinCoberturaIncidentes: Boolean = false,
    val coberturaParcial: Boolean = false,
    val punto: String? = null,
    @SerialName("nearest_cm") val nearestCm: Long? = null,
)

@Serializable
data class RutaGrafo(
    val geometria: LineaGeoJson,
    val distanciaM: Double? = null,
    val duracionS: Double? = null,
    val tramos: List<TramoRuta> = emptyList(),
)

/** Tramo recorrido de una ruta del grafo, con el sentido de la arista. */
@Serializable
data class TramoRuta(val idTramo: Long, val desdeNodo: Long, val hastaNodo: Long)

@Serializable
data class LineaGeoJson(val type: String = "LineString", val coordinates: List<List<Double>> = emptyList())
