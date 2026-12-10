package com.visordatossig.alerta.turno

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.PosicionCuadrillaRequest
import com.visordatossig.alerta.network.apiCallNoContent
import com.visordatossig.alerta.roles.Mode
import com.visordatossig.alerta.roles.modesFor
import com.visordatossig.alerta.session.SessionStore
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.yield
import java.time.Clock
import java.time.Duration
import java.time.Instant
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter

/** Una posición del GPS durante el turno. [tomadoEn]: hora (reloj del teléfono) en que se midió. */
data class PuntoTurno(
    val lat: Double,
    val lon: Double,
    val precisionM: Double?,
    val rumboGrados: Double?,
    val velocidadMs: Double?,
    val tomadoEn: Instant,
)

/** Estado del turno que ven las pantallas de Cuadrilla (Turno y Manos libres) y la notificación. */
data class TurnoEstado(
    val activo: Boolean = false,
    val desde: Instant? = null,
    /** Hora en que la API confirmó la última posición (204). */
    val ultimoEnvio: Instant? = null,
    /** El último envío falló por red, 429 o 5xx: se manda la posición más nueva al volver la señal. */
    val sinConexion: Boolean = false,
    /** Todavía no hay una posición del GPS, o la última tiene más de 2 minutos. */
    val esperandoUbicacion: Boolean = false,
    /** Mensaje en voseo al terminar (a mano, 401, 403, cierre de sesión, pérdida del rol) o al no poder iniciar. */
    val mensaje: String? = null,
    /** El turno terminó porque la API respondió 401: hay que volver a ingresar. */
    val sesionVencida: Boolean = false,
)

object TurnoMensajes {
    const val TERMINADO = "Terminaste el turno. Dejamos de compartir tu ubicación."
    const val SESION_VENCIDA = "Tu sesión venció y dejamos de compartir tu ubicación. Ingresá de nuevo para iniciar otro turno."
    const val SIN_ROL = "Tu cuenta ya no tiene el rol Cuadrilla: terminamos el turno y dejamos de compartir tu ubicación."
    const val SIN_ROL_INICIO = "Solo una cuenta con el rol Cuadrilla puede iniciar un turno."
    const val SESION_CERRADA = "Se cerró la sesión: terminamos el turno y dejamos de compartir tu ubicación."
    const val SIN_PERMISO =
        "Sin permiso de ubicación precisa no podemos compartir tu posición durante el turno. Activalo en los ajustes del " +
            "teléfono y volvé a intentar."
}

/** Resultado de `POST /api/cuadrillas/posicion` (C7). */
sealed interface EnvioPosicion {
    data object Ok : EnvioPosicion
    /** 400: coordenadas inválidas; el punto se descarta. */
    data class Invalido(val message: String) : EnvioPosicion
    /** 401 (la renovación de la sesión ya falló en el interceptor). */
    data object SesionVencida : EnvioPosicion
    /** 403: la cuenta no tiene el rol Cuadrilla. */
    data object SinRol : EnvioPosicion
    /** Sin red, 429 o error del servidor. */
    data class Reintentar(val message: String) : EnvioPosicion
}

fun interface PosicionSender {
    suspend fun enviar(body: PosicionCuadrillaRequest): EnvioPosicion
}

class ApiPosicionSender(private val api: CuadrillasApi) : PosicionSender {
    override suspend fun enviar(body: PosicionCuadrillaRequest): EnvioPosicion =
        when (val r = apiCallNoContent { api.posicion(body) }) {
            is ApiResult.Ok -> EnvioPosicion.Ok
            is ApiResult.Network -> EnvioPosicion.Reintentar(r.message)
            is ApiResult.Problem -> when (r.status) {
                400 -> EnvioPosicion.Invalido(r.message)
                401 -> EnvioPosicion.SesionVencida
                403 -> EnvioPosicion.SinRol
                else -> EnvioPosicion.Reintentar(r.message)
            }
        }
}

/** Servicio en primer plano de tipo `location` (TurnoService) con la notificación fija del turno. */
interface TurnoServicio {
    fun iniciar()
    fun detener()
}

/** Reintento en segundo plano (WorkManager, con red) de un `fin` que no salió. */
fun interface FinScheduler {
    fun programar()
}

/** «Cerrar sesión» termina el turno antes de borrar la sesión (el `fin` necesita el token). */
fun interface CierreDeTurno {
    suspend fun alCerrarSesion()
}

/**
 * Turno de cuadrilla con GPS (S29, fase 5, D1, contrato C7). Con el turno iniciado, [correr] (lo llama TurnoService, que
 * sigue con la pantalla apagada) manda cada [INTERVALO_MS] la posición más nueva a `POST /api/cuadrillas/posicion` con
 * `turno: "activo"` y las ejecuciones en cola; al terminar manda `turno: "fin"` y se detiene.
 *
 * - Sin conexión no se acumulan puntos: queda solo el último, y uno de más de [MAX_EDAD] no se manda.
 * - 401 detiene el turno con el aviso de la sesión; 403 (sin rol Cuadrilla) lo detiene; 400 descarta ese punto.
 * - El turno se guarda en [TurnoStore]: sobrevive a la muerte del proceso y [restaurar] vuelve a mostrar la notificación.
 * - Termina al cerrar sesión ([alCerrarSesion], con `fin`), al borrarse la sesión (cuenta eliminada, sesión rechazada)
 *   o al perder el rol Cuadrilla ([observarSesion]).
 */
class TurnoController(
    private val store: TurnoStore,
    private val session: SessionStore,
    private val sender: PosicionSender,
    private val enCola: suspend () -> Int,
    private val servicio: TurnoServicio,
    private val fin: FinScheduler,
    private val clock: Clock,
) : CierreDeTurno {

    private val _estado = MutableStateFlow(inicial())
    val estado: StateFlow<TurnoEstado> = _estado.asStateFlow()

    /** Un envío a la vez: el `fin` siempre sale después de un `activo` en curso. */
    private val envio = Mutex()

    @Volatile
    private var ultimo: PuntoTurno? = null

    /** Hora del último punto ya consumido (enviado, descartado por 400 o por viejo): no se vuelve a mandar. */
    @Volatile
    private var consumidoHasta: Instant? = null

    private fun inicial(): TurnoEstado {
        val guardado = store.leer() ?: return TurnoEstado()
        if (!cuentaValida(guardado)) {
            store.borrar()
            return TurnoEstado()
        }
        return TurnoEstado(activo = true, desde = guardado.desde, esperandoUbicacion = true)
    }

    private fun cuentaValida(guardado: TurnoStore.Guardado): Boolean {
        val actual = session.current() ?: return false
        val cuenta = actual.cuenta ?: return true
        return cuenta.id == guardado.idCuenta && esCuadrilla(cuenta.roles)
    }

    private fun esCuadrilla(roles: List<String>) = Mode.Cuadrilla in modesFor(roles)

    /** «Iniciar turno» (después de la explicación y los permisos). False si la cuenta no tiene el rol Cuadrilla. */
    fun iniciar(): Boolean {
        val cuenta = session.current()?.cuenta
        if (cuenta == null || !esCuadrilla(cuenta.roles)) {
            _estado.value = TurnoEstado(mensaje = TurnoMensajes.SIN_ROL_INICIO)
            return false
        }
        if (!_estado.value.activo) {
            val desde = clock.instant()
            ultimo = null
            consumidoHasta = null
            store.guardar(TurnoStore.Guardado(cuenta.id, desde))
            _estado.value = TurnoEstado(activo = true, desde = desde, esperandoUbicacion = true)
        }
        servicio.iniciar()
        return true
    }

    /**
     * Con la app a la vista (MainActivity.onStart): si el turno sigue guardado para esta cuenta vuelve a levantar el
     * servicio y su notificación; si quedó un `fin` sin enviar lo reprograma.
     */
    fun restaurar() {
        if (store.finPendiente() != null) fin.programar()
        if (!_estado.value.activo) return
        val guardado = store.leer()
        if (guardado != null && cuentaValida(guardado)) servicio.iniciar() else detenerLocal(TurnoMensajes.SESION_CERRADA)
    }

    fun alRecibirPunto(punto: PuntoTurno) {
        ultimo = punto
    }

    /** Bucle del servicio: guarda cada posición del GPS y manda la más nueva cada [INTERVALO_MS] mientras dure el turno. */
    suspend fun correr(puntos: Flow<PuntoTurno>) = coroutineScope {
        if (!_estado.value.activo) return@coroutineScope
        val colector = launch { puntos.collect { alRecibirPunto(it) } }
        yield()
        while (_estado.value.activo) {
            enviarUltimo()
            if (!_estado.value.activo) break
            withTimeoutOrNull(INTERVALO_MS) { _estado.first { !it.activo } }
        }
        colector.cancel()
    }

    /** Un envío del turno: la posición más nueva, si no se mandó todavía y tiene [MAX_EDAD] o menos. */
    suspend fun enviarUltimo() = envio.withLock {
        if (!_estado.value.activo) return@withLock
        val punto = ultimo
        val ahora = clock.instant()
        if (punto == null) {
            actualizar { it.copy(esperandoUbicacion = true) }
            return@withLock
        }
        val consumido = consumidoHasta?.let { !punto.tomadoEn.isAfter(it) } == true
        val viejo = Duration.between(punto.tomadoEn, ahora) > MAX_EDAD
        if (viejo) {
            consumidoHasta = punto.tomadoEn
            actualizar { it.copy(esperandoUbicacion = true) }
            return@withLock
        }
        if (consumido) return@withLock
        when (val r = sender.enviar(punto.aPedido(TURNO_ACTIVO, cola(), punto.tomadoEn))) {
            EnvioPosicion.Ok -> {
                consumidoHasta = punto.tomadoEn
                if (_estado.value.activo) store.guardarUltimoPunto(punto)
                actualizar { it.copy(ultimoEnvio = ahora, sinConexion = false, esperandoUbicacion = false) }
            }
            is EnvioPosicion.Invalido -> consumidoHasta = punto.tomadoEn
            is EnvioPosicion.Reintentar -> actualizar { it.copy(sinConexion = true) }
            EnvioPosicion.SesionVencida -> detenerLocal(TurnoMensajes.SESION_VENCIDA, sesionVencida = true)
            EnvioPosicion.SinRol -> detenerLocal(TurnoMensajes.SIN_ROL)
        }
    }

    /** «Terminar turno» (pantalla o notificación): detiene el servicio y manda `turno: "fin"` con la última posición. */
    suspend fun terminar(mensaje: String = TurnoMensajes.TERMINADO) {
        if (!_estado.value.activo) return
        val punto = ultimo ?: store.ultimoPunto()
        detenerLocal(mensaje)
        if (punto == null) return // la API nunca recibió una posición de este turno
        envio.withLock {
            val pedido = punto.aPedido(TURNO_FIN, cola(), clock.instant())
            if (sender.enviar(pedido) is EnvioPosicion.Reintentar) {
                store.guardarFinPendiente(pedido)
                fin.programar()
            }
        }
    }

    override suspend fun alCerrarSesion() = terminar(TurnoMensajes.SESION_CERRADA)

    /** Reintento del `fin` (TurnoFinWorker). True cuando no hay que reintentar más. */
    suspend fun enviarFinPendiente(): Boolean {
        val pedido = store.finPendiente() ?: return true
        val hora = runCatching { OffsetDateTime.parse(pedido.fechaDispositivo).toInstant() }.getOrNull()
        if (hora == null || Duration.between(hora, clock.instant()) > VENCE_FIN) {
            store.borrarFinPendiente()
            return true
        }
        if (sender.enviar(pedido) is EnvioPosicion.Reintentar) return false
        store.borrarFinPendiente()
        return true
    }

    /** Sigue la sesión: sin sesión, con otra cuenta o sin el rol Cuadrilla, el turno termina (sin `fin`: no hay permiso). */
    suspend fun observarSesion() {
        session.session.collect { actual ->
            if (!_estado.value.activo) return@collect
            val cuenta = actual?.cuenta
            when {
                actual == null -> detenerLocal(TurnoMensajes.SESION_CERRADA)
                cuenta != null && !esCuadrilla(cuenta.roles) -> detenerLocal(TurnoMensajes.SIN_ROL)
                cuenta != null && store.leer()?.idCuenta?.let { it != cuenta.id } == true -> detenerLocal(TurnoMensajes.SESION_CERRADA)
            }
        }
    }

    fun limpiarMensaje() = _estado.update { it.copy(mensaje = null, sesionVencida = false) }

    private fun detenerLocal(mensaje: String?, sesionVencida: Boolean = false) {
        ultimo = null
        consumidoHasta = null
        store.borrar()
        _estado.value = TurnoEstado(mensaje = mensaje, sesionVencida = sesionVencida)
        servicio.detener()
    }

    private fun actualizar(cambio: (TurnoEstado) -> TurnoEstado) = _estado.update { if (it.activo) cambio(it) else it }

    private suspend fun cola(): Int = runCatching { enCola() }.getOrDefault(0)

    private fun PuntoTurno.aPedido(turno: String, ejecucionesEnCola: Int, fecha: Instant) = PosicionCuadrillaRequest(
        lat = lat,
        lon = lon,
        precisionM = precisionM,
        rumboGrados = rumboGrados,
        velocidadMs = velocidadMs,
        fechaDispositivo = OffsetDateTime.ofInstant(fecha, clock.zone).format(DateTimeFormatter.ISO_OFFSET_DATE_TIME),
        ejecucionesEnCola = ejecucionesEnCola,
        turno = turno,
    )

    companion object {
        /** Cada cuánto se manda la posición (D1, C7: la API guarda a lo sumo un punto cada 5 s). */
        const val INTERVALO_MS = 15_000L
        /** Un punto más viejo que esto no se manda (la Sala lo marca «Sin conexión» a los 120 s). */
        val MAX_EDAD: Duration = Duration.ofMinutes(2)
        /** La API deja de mostrar una cuadrilla sin puntos en 12 h: un `fin` más viejo ya no hace falta. */
        val VENCE_FIN: Duration = Duration.ofHours(12)
        const val TURNO_ACTIVO = "activo"
        const val TURNO_FIN = "fin"
    }
}
