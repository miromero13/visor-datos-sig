package com.visordatossig.alerta.turno

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.PosicionCuadrillaRequest
import com.visordatossig.alerta.session.KeyValueStorage
import kotlinx.serialization.Serializable
import java.time.Instant

/**
 * Estado del turno en las preferencias privadas de la app (`alerta_turno`, fuera de las copias de seguridad por
 * `data_extraction_rules.xml`), para que el turno sobreviva a la muerte del proceso (S29, D1). Guarda la cuenta, la hora
 * de inicio, la última posición enviada (para mandar el `fin` después de reiniciar) y un `fin` que no salió por falta de
 * red. Al terminar el turno se borra todo menos el `fin` pendiente, que se borra al enviarlo o al vencer.
 */
class TurnoStore(private val storage: KeyValueStorage) {

    data class Guardado(val idCuenta: String, val desde: Instant)

    fun leer(): Guardado? = storage.get(KEY_TURNO)?.let { raw ->
        runCatching { ApiJson.decodeFromString(TurnoGuardado.serializer(), raw) }.getOrNull()
            ?.let { Guardado(it.idCuenta, Instant.ofEpochMilli(it.desdeMs)) }
    }

    fun guardar(turno: Guardado) =
        storage.put(KEY_TURNO, ApiJson.encodeToString(TurnoGuardado.serializer(), TurnoGuardado(turno.idCuenta, turno.desde.toEpochMilli())))

    /** Termina el turno guardado: borra la cuenta, la hora de inicio y la última posición (no el `fin` pendiente). */
    fun borrar() {
        storage.remove(KEY_TURNO)
        storage.remove(KEY_ULTIMO_PUNTO)
    }

    fun ultimoPunto(): PuntoTurno? = storage.get(KEY_ULTIMO_PUNTO)?.let { raw ->
        runCatching { ApiJson.decodeFromString(PuntoGuardado.serializer(), raw) }.getOrNull()?.let {
            PuntoTurno(it.lat, it.lon, it.precisionM, it.rumboGrados, it.velocidadMs, Instant.ofEpochMilli(it.tomadoEnMs))
        }
    }

    fun guardarUltimoPunto(p: PuntoTurno) = storage.put(
        KEY_ULTIMO_PUNTO,
        ApiJson.encodeToString(
            PuntoGuardado.serializer(),
            PuntoGuardado(p.lat, p.lon, p.precisionM, p.rumboGrados, p.velocidadMs, p.tomadoEn.toEpochMilli()),
        ),
    )

    fun finPendiente(): PosicionCuadrillaRequest? = storage.get(KEY_FIN_PENDIENTE)?.let { raw ->
        runCatching { ApiJson.decodeFromString(PosicionCuadrillaRequest.serializer(), raw) }.getOrNull()
    }

    fun guardarFinPendiente(pedido: PosicionCuadrillaRequest) =
        storage.put(KEY_FIN_PENDIENTE, ApiJson.encodeToString(PosicionCuadrillaRequest.serializer(), pedido))

    fun borrarFinPendiente() = storage.remove(KEY_FIN_PENDIENTE)

    @Serializable
    private data class TurnoGuardado(val idCuenta: String, val desdeMs: Long)

    @Serializable
    private data class PuntoGuardado(
        val lat: Double,
        val lon: Double,
        val precisionM: Double? = null,
        val rumboGrados: Double? = null,
        val velocidadMs: Double? = null,
        val tomadoEnMs: Long,
    )

    companion object {
        const val PREFS = "alerta_turno"
        private const val KEY_TURNO = "turno_activo"
        private const val KEY_ULTIMO_PUNTO = "turno_ultimo_punto"
        private const val KEY_FIN_PENDIENTE = "turno_fin_pendiente"
    }
}
