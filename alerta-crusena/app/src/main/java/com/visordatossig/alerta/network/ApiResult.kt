package com.visordatossig.alerta.network

import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import retrofit2.Response
import java.io.IOException

/** Resultado de una llamada a la API con el mensaje (en voseo) que se muestra tal cual. */
sealed interface ApiResult<out T> {
    data class Ok<T>(val data: T) : ApiResult<T>
    /**
     * La API respondió con un error; [message] es el `detail` del problema o un texto propio. [code]: `codigo` del
     * problema, si lo trae (por ejemplo `SinRutaSegura`).
     */
    data class Problem(val status: Int, val message: String, val code: String? = null) : ApiResult<Nothing>
    /** Sin red o respuesta ilegible. */
    data class Network(val message: String) : ApiResult<Nothing>
}

object ApiMessages {
    const val NETWORK = "No pudimos conectar con Alerta Cruceña. Revisá tu conexión y volvé a intentar."
    const val SERVER = "Alerta Cruceña no responde ahora. Volvé a intentar en unos minutos."
    const val UNAUTHORIZED = "Tu sesión venció. Ingresá de nuevo."
    const val FORBIDDEN = "Tu cuenta no tiene permiso para hacer esto."
    const val TOO_MANY = "Hiciste muchos pedidos seguidos. Esperá unos minutos y volvé a intentar."
}

/** `detail` de un problema RFC 7807, si la respuesta lo trae. */
fun Response<*>.problemDetail(json: Json = ApiJson): String? = problemDetails(json)?.detail?.takeIf(String::isNotBlank)

/** El problema RFC 7807 de la respuesta, si lo trae (lee el cuerpo de error una sola vez). */
fun Response<*>.problemDetails(json: Json = ApiJson): ProblemDetails? = runCatching {
    errorBody()?.string()?.takeIf { it.isNotBlank() }?.let { json.decodeFromString(ProblemDetails.serializer(), it) }
}.getOrNull()

fun defaultMessageFor(status: Int): String = when (status) {
    401 -> ApiMessages.UNAUTHORIZED
    403 -> ApiMessages.FORBIDDEN
    429 -> ApiMessages.TOO_MANY
    else -> ApiMessages.SERVER
}

/** Ejecuta [block] y desenvuelve `{ data }`; los errores de la API conservan su `detail`. */
suspend fun <T> apiCall(json: Json = ApiJson, block: suspend () -> Response<Envelope<T>>): ApiResult<T> {
    val response = try {
        block()
    } catch (_: IOException) {
        return ApiResult.Network(ApiMessages.NETWORK)
    } catch (_: SerializationException) {
        return ApiResult.Network(ApiMessages.SERVER)
    }
    val body = response.body()
    if (response.isSuccessful && body != null) return ApiResult.Ok(body.data)
    val problem = response.problemDetails(json)
    return ApiResult.Problem(
        response.code(),
        problem?.detail?.takeIf(String::isNotBlank) ?: defaultMessageFor(response.code()),
        problem?.codigo?.takeIf(String::isNotBlank),
    )
}

/** Como [apiCall], para respuestas sin cuerpo (204 de un DELETE). */
suspend fun apiCallNoContent(json: Json = ApiJson, block: suspend () -> Response<okhttp3.ResponseBody>): ApiResult<Unit> {
    val response = try {
        block()
    } catch (_: IOException) {
        return ApiResult.Network(ApiMessages.NETWORK)
    }
    if (response.isSuccessful) {
        response.body()?.close()
        return ApiResult.Ok(Unit)
    }
    return ApiResult.Problem(response.code(), response.problemDetail(json) ?: defaultMessageFor(response.code()))
}
