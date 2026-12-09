package com.visordatossig.alerta.push

import com.visordatossig.alerta.network.ApiResult
import com.visordatossig.alerta.network.DispositivoPush
import com.visordatossig.alerta.network.DispositivoRequest
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.network.apiCall
import com.visordatossig.alerta.network.apiCallNoContent
import com.visordatossig.alerta.session.KeyValueStorage
import com.visordatossig.alerta.session.SessionStore
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * Token de notificaciones del teléfono. Con `app/google-services.json` es Firebase Cloud Messaging
 * (`src/pushFcm`); sin él, [NoPushTokenSource] (`src/pushNone`): la app funciona sin avisos push.
 */
interface PushTokenSource {
    /** False cuando la compilación no tiene Firebase configurado. */
    val available: Boolean

    /** Token actual, o null si el teléfono no pudo darlo (sin Google Play Services, sin red con FCM…). */
    suspend fun token(): String?
}

object NoPushTokenSource : PushTokenSource {
    override val available: Boolean = false
    override suspend fun token(): String? = null
}

/** Registro en segundo plano (WorkManager, con red y reintentos): al iniciar sesión y cuando FCM cambia el token. */
interface PushScheduler {
    fun schedule()
    fun cancel()
}

/** Paso del cierre de sesión: da de baja el dispositivo mientras la sesión sigue vigente. */
fun interface PushUnregistration {
    /** Id del dispositivo dado de baja (para `POST /api/auth/alerta/logout`), o null si no había uno registrado. */
    suspend fun unregisterForLogout(): String?
}

object PushMessages {
    const val NOT_CONFIGURED = "Avisos push no configurados"
    const val NOT_CONFIGURED_DETAIL =
        "Esta versión de la app no tiene Firebase Cloud Messaging configurado: no vas a recibir avisos en el teléfono. " +
            "Los incidentes confirmados igual aparecen en el mapa."
    const val NO_TOKEN = "El teléfono todavía no pudo conectarse con el servicio de avisos. Volvé a intentar en unos minutos."
    const val BLOCKED = "Avisos bloqueados en este teléfono"
    const val BLOCKED_DETAIL =
        "Activá las notificaciones de Alerta Cruceña para enterarte cuando se confirme un incidente cerca de tus lugares guardados."
    const val REGISTERING = "Registrando este teléfono para recibir avisos…"
    const val REGISTERING_DETAIL = "Si no tenés conexión, lo volvemos a intentar cuando vuelva."
    const val ACTIVE = "Avisos activos en este teléfono"
    const val ACTIVE_DETAIL =
        "Te avisamos cuando se confirme un incidente cerca de un lugar guardado que tenga «Recibir avisos» activado."
    const val PENDIENTES_LABEL = "Avisarme de cada reporte nuevo para revisar"
    const val PENDIENTES_DETAIL = "Solo en este teléfono. Al cerrar sesión se apaga."
    const val PENDIENTES_ON = "Listo: te avisamos en este teléfono cuando llegue un reporte nuevo para revisar."
    const val PENDIENTES_OFF = "Listo: ya no te avisamos de los reportes nuevos en este teléfono."
}

sealed interface PushResult {
    data object NotConfigured : PushResult
    data object NoSession : PushResult
    data class Registered(val device: DispositivoPush) : PushResult
    data class Failed(val message: String, val retry: Boolean) : PushResult
}

/**
 * Dispositivo registrado en la API (id del servidor, cuenta y elección de avisos de pendientes). No guarda el token:
 * siempre se le pide a FCM. El id no es secreto, pero se borra al cerrar sesión.
 */
class PushDeviceStore(private val storage: KeyValueStorage, private val json: Json) {

    @Serializable
    data class Device(val id: String, val accountId: String?, val avisosPendientes: Boolean)

    private val lock = Any()
    private val state: MutableStateFlow<Device?> by lazy { MutableStateFlow(load()) }

    val device: StateFlow<Device?> get() = state.asStateFlow()

    fun save(device: Device) {
        synchronized(lock) {
            storage.put(KEY, json.encodeToString(Device.serializer(), device))
            state.value = device
        }
    }

    fun clear() {
        synchronized(lock) {
            storage.remove(KEY)
            state.value = null
        }
    }

    private fun load(): Device? {
        val stored = storage.get(KEY) ?: return null
        return runCatching { json.decodeFromString(Device.serializer(), stored) }.getOrElse {
            storage.remove(KEY)
            null
        }
    }

    companion object {
        const val KEY = "alerta_push_device_v1"
    }
}

/**
 * Registro del teléfono para avisos (PT-28) en `POST /api/push/dispositivos` y baja al cerrar sesión. El aviso de
 * reportes pendientes (PT-47) es por dispositivo: se recuerda y se vuelve a mandar cuando FCM renueva el token.
 */
class PushRegistrar(
    private val api: PushApi,
    private val tokens: PushTokenSource,
    private val store: PushDeviceStore,
    private val session: SessionStore,
    private val scheduler: PushScheduler,
) : PushUnregistration {

    private val mutex = Mutex()

    val configured: Boolean get() = tokens.available

    val device: StateFlow<PushDeviceStore.Device?> get() = store.device

    /** Con Firebase y sesión, encola el registro (se reintenta con red). */
    fun scheduleSync() {
        if (configured && session.current() != null) scheduler.schedule()
    }

    /**
     * Registra el token actual. [avisosPendientes] null conserva la elección guardada para esta cuenta (una cuenta
     * nueva en el mismo teléfono empieza sin el aviso).
     */
    suspend fun register(avisosPendientes: Boolean? = null): PushResult = mutex.withLock {
        if (!tokens.available) return PushResult.NotConfigured
        val current = session.current() ?: return PushResult.NoSession
        val accountId = current.cuenta?.id
        val token = tokens.token()?.trim()?.takeIf { it.isNotEmpty() } ?: return PushResult.Failed(PushMessages.NO_TOKEN, retry = true)
        val stored = store.device.value?.takeIf { it.accountId == accountId }
        val flag = avisosPendientes ?: stored?.avisosPendientes ?: false
        when (val result = apiCall { api.registrar(DispositivoRequest(token = token, plataforma = PLATAFORMA, avisosPendientes = flag)) }) {
            is ApiResult.Ok -> {
                store.save(PushDeviceStore.Device(result.data.id, accountId, result.data.avisosPendientes))
                PushResult.Registered(result.data)
            }
            is ApiResult.Problem -> PushResult.Failed(result.message, retry = result.status == 408 || result.status == 429 || result.status >= 500)
            is ApiResult.Network -> PushResult.Failed(result.message, retry = true)
        }
    }

    /**
     * `DELETE /api/push/dispositivos/{id}` antes del logout (backend/docs/notificaciones.md). El dispositivo se olvida
     * aunque falle la red: el id viaja igual al logout, que también lo da de baja.
     */
    override suspend fun unregisterForLogout(): String? = mutex.withLock {
        scheduler.cancel()
        val device = store.device.value ?: return null
        if (session.current() != null) apiCallNoContent { api.eliminar(device.id) }
        store.clear()
        device.id
    }

    private companion object {
        const val PLATAFORMA = "Android"
    }
}
