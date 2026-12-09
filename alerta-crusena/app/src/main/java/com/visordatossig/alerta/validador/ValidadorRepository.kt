package com.visordatossig.alerta.validador

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.BandejaData
import com.visordatossig.alerta.network.DerivarRequest
import com.visordatossig.alerta.network.DetalleIncidenteData
import com.visordatossig.alerta.network.EntidadResponsable
import com.visordatossig.alerta.network.FusionarRequest
import com.visordatossig.alerta.network.IncidenteEquipo
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.RechazarRequest
import com.visordatossig.alerta.network.TipoIncidente
import com.visordatossig.alerta.network.ValidarRequest
import com.visordatossig.alerta.network.apiCall
import com.visordatossig.alerta.network.defaultMessageFor
import com.visordatossig.alerta.network.problemDetail
import java.io.IOException

/** Bandejas del modo Validador: los pendientes para revisar y los activos (para derivar o resolver). */
enum class Bandeja(val estados: String, val label: String) {
    Pendientes("Pendiente", "Pendientes"),
    Activos("Validado,Derivado", "Validados"),
}

object ValidadorMessages {
    const val MAX_HORAS = 8760.0
    const val HORAS_INVALIDAS = "La vigencia va de más de 0 a 8760 horas."
    const val ENTIDADES_SIN_PERMISO =
        "Tu cuenta ya no tiene permiso para derivar (puede que te hayan quitado el rol de validación). Pedile ayuda a una persona administradora."
    const val SIN_ENTIDADES = "Todavía no hay entidades responsables cargadas. Una persona administradora las carga desde el panel."
    const val SIN_FOTO = "El incidente no tiene foto."
}

/**
 * Cuerpo de `POST /api/incidentes/{id}/validar`. Sin cambios viaja vacío y la API usa la vigencia por defecto del tipo
 * (D31, V25). Solo se manda `idTipo` si se corrigió el tipo, `vigenciaHoras` si se cambió la propuesta del tipo y
 * `hastaResolver` solo en tipos que lo admiten.
 */
fun buildValidarRequest(originalIdTipo: Int, chosen: TipoIncidente, hours: Double?, untilResolved: Boolean): Pair<ValidarRequest?, String?> {
    val idTipo = chosen.idTipo.takeIf { it != originalIdTipo }
    if (untilResolved && chosen.vigenciaHastaResolver) return ValidarRequest(idTipo = idTipo, hastaResolver = true) to null
    if (hours != null && (!hours.isFinite() || hours <= 0.0 || hours > ValidadorMessages.MAX_HORAS)) return null to ValidadorMessages.HORAS_INVALIDAS
    val changed = hours != null && hours != chosen.vigenciaPorDefectoHoras?.toDouble()
    return ValidarRequest(idTipo = idTipo, vigenciaHoras = if (changed) hours else null) to null
}

/** Modo Validador (PT-25) sobre los endpoints del equipo (backend/docs/incidentes.md). */
class ValidadorRepository(private val api: IncidentesApi) {

    suspend fun inbox(bandeja: Bandeja): ApiResult<BandejaData> = apiCall { api.bandeja(bandeja.estados, page = 1, pageSize = 100) }

    suspend fun detail(id: String): ApiResult<DetalleIncidenteData> = apiCall { api.detalle(id) }

    /** La foto sin metadatos; solo el equipo la puede pedir (un ciudadano recibe 403). */
    suspend fun photo(id: String): ApiResult<ByteArray> {
        val response = try {
            api.foto(id)
        } catch (_: IOException) {
            return ApiResult.Network(ApiMessages.NETWORK)
        }
        val body = response.body()
        if (response.isSuccessful && body != null) {
            return try {
                ApiResult.Ok(body.use { it.bytes() })
            } catch (_: IOException) {
                ApiResult.Network(ApiMessages.NETWORK)
            }
        }
        return ApiResult.Problem(response.code(), response.problemDetail(ApiJson) ?: if (response.code() == 404) ValidadorMessages.SIN_FOTO else defaultMessageFor(response.code()))
    }

    suspend fun validate(id: String, request: ValidarRequest): ApiResult<IncidenteEquipo> = action { api.validar(id, request) }

    suspend fun derive(id: String, idEntidad: Int): ApiResult<IncidenteEquipo> = action { api.derivar(id, DerivarRequest(idEntidad)) }

    suspend fun reject(id: String, motivo: String?): ApiResult<IncidenteEquipo> =
        action { api.rechazar(id, RechazarRequest(motivo?.trim()?.takeIf { it.isNotEmpty() })) }

    suspend fun merge(id: String, idDestino: String): ApiResult<IncidenteEquipo> = action { api.fusionar(id, FusionarRequest(idDestino)) }

    suspend fun resolve(id: String): ApiResult<IncidenteEquipo> = action { api.resolver(id) }

    /** Entidades activas para derivar (`GET /api/entidades/activas`, Validador o Administrador): un 403 se explica. */
    suspend fun entities(): ApiResult<List<EntidadResponsable>> = when (val r = apiCall { api.entidades() }) {
        is ApiResult.Ok -> ApiResult.Ok(r.data.items.filter { it.activa })
        is ApiResult.Problem -> if (r.status == 403) ApiResult.Problem(403, ValidadorMessages.ENTIDADES_SIN_PERMISO) else r
        is ApiResult.Network -> r
    }

    private suspend fun action(block: suspend () -> retrofit2.Response<com.visordatossig.alerta.network.Envelope<com.visordatossig.alerta.network.AccionIncidenteData>>): ApiResult<IncidenteEquipo> =
        when (val r = apiCall(block = block)) {
            is ApiResult.Ok -> ApiResult.Ok(r.data.incidente)
            is ApiResult.Problem -> r
            is ApiResult.Network -> r
        }
}
