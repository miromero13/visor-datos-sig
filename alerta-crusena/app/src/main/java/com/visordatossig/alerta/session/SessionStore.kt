package com.visordatossig.alerta.session

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.json.Json
import java.util.Base64

/** Sesión actual de la API. Síncrona: la usa el interceptor de OkHttp, que corre en hilos de red. */
interface SessionStore {
    val session: StateFlow<ApiSession?>
    fun current(): ApiSession? = session.value
    fun save(session: ApiSession)
    fun clear()
}

/** Almacenamiento clave-valor donde solo se guarda texto cifrado. */
interface KeyValueStorage {
    fun get(key: String): String?
    fun put(key: String, value: String)
    fun remove(key: String)
}

/** Cifrado autenticado (AEAD). En el teléfono: Tink AES-256-GCM con la clave maestra en Android Keystore. */
interface SessionCipher {
    fun encrypt(plaintext: ByteArray, associatedData: ByteArray): ByteArray
    fun decrypt(ciphertext: ByteArray, associatedData: ByteArray): ByteArray
}

/**
 * Guarda la sesión como JSON cifrado (Base64) en [storage]. Si el valor guardado no se puede descifrar o leer
 * (otra clave, restauración de otro teléfono, formato viejo) se borra y no hay sesión: se vuelve a ingresar.
 */
class EncryptedSessionStore(
    private val storage: KeyValueStorage,
    private val cipher: SessionCipher,
    private val json: Json,
) : SessionStore {

    private val lock = Any()
    private val state: MutableStateFlow<ApiSession?> by lazy { MutableStateFlow(load()) }

    override val session: StateFlow<ApiSession?> get() = state.asStateFlow()

    override fun save(session: ApiSession) {
        synchronized(lock) {
            val plaintext = json.encodeToString(ApiSession.serializer(), session).encodeToByteArray()
            storage.put(KEY, Base64.getEncoder().encodeToString(cipher.encrypt(plaintext, ASSOCIATED_DATA)))
            state.value = session
        }
    }

    override fun clear() {
        synchronized(lock) {
            storage.remove(KEY)
            state.value = null
        }
    }

    private fun load(): ApiSession? {
        val stored = storage.get(KEY) ?: return null
        return runCatching {
            val plaintext = cipher.decrypt(Base64.getDecoder().decode(stored), ASSOCIATED_DATA)
            json.decodeFromString(ApiSession.serializer(), plaintext.decodeToString())
        }.getOrElse {
            storage.remove(KEY)
            null
        }
    }

    companion object {
        const val KEY = "alerta_session_v1"
        private val ASSOCIATED_DATA = "alerta-crucena/session/v1".encodeToByteArray()
    }
}
