package com.visordatossig.alerta.testing

import com.visordatossig.alerta.network.Cuenta
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.session.KeyValueStorage
import com.visordatossig.alerta.session.SessionCipher
import com.visordatossig.alerta.session.SessionStore
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import java.util.concurrent.ConcurrentHashMap

/** Solo pruebas: almacenamiento en memoria. */
class MemoryStorage : KeyValueStorage {
    val values = ConcurrentHashMap<String, String>()
    override fun get(key: String): String? = values[key]
    override fun put(key: String, value: String) { values[key] = value }
    override fun remove(key: String) { values.remove(key) }
}

/**
 * Solo pruebas: cifrado reversible (XOR) que, como un AEAD, falla con otra clave o con otros datos asociados.
 * En el teléfono se usa Tink AES-256-GCM.
 */
class FakeCipher(private val key: Byte = 0x5A) : SessionCipher {
    override fun encrypt(plaintext: ByteArray, associatedData: ByteArray): ByteArray =
        byteArrayOf(key) + tag(associatedData) + plaintext.xor()

    override fun decrypt(ciphertext: ByteArray, associatedData: ByteArray): ByteArray {
        require(ciphertext.size >= 5 && ciphertext[0] == key) { "otra clave" }
        require(ciphertext.copyOfRange(1, 5).contentEquals(tag(associatedData))) { "otros datos asociados" }
        return ciphertext.copyOfRange(5, ciphertext.size).xor()
    }

    private fun ByteArray.xor(): ByteArray = ByteArray(size) { (this[it].toInt() xor key.toInt()).toByte() }

    private fun tag(ad: ByteArray): ByteArray = ad.contentHashCode().let { h -> ByteArray(4) { (h shr (it * 8)).toByte() } }
}

/** Solo pruebas: almacén de sesión en memoria. */
class MemorySessionStore(initial: ApiSession? = null) : SessionStore {
    private val state = MutableStateFlow(initial)
    @Volatile var saves = 0
    override val session: StateFlow<ApiSession?> get() = state
    override fun save(session: ApiSession) { saves++; state.value = session }
    override fun clear() { state.value = null }
}

fun cuenta(vararg roles: String) = Cuenta(
    id = "8b0c3a51-1111-4c8e-9f00-000000000001",
    email = "persona@example.com",
    nombre = "Persona de prueba",
    roles = roles.toList(),
    estado = "Activa",
)

private fun rolesJson(roles: List<String>) = roles.joinToString(",") { "\"$it\"" }

/** Forma real de `POST /api/auth/google` y `/api/auth/alerta/refresh` (CuentaEndpoints.Envelope). */
fun sesionJson(access: String, refresh: String, roles: List<String> = listOf("Ciudadano"), expiresAt: String = "2099-01-01T00:00:00+00:00") =
    """{"data":{"cuenta":{"id":"8b0c3a51-1111-4c8e-9f00-000000000001","email":"persona@example.com",""" +
        """"nombre":"Persona de prueba","roles":[${rolesJson(roles)}],"estado":"Activa","vinculadaLocal":false,""" +
        """"fechaAlta":"2026-12-01T10:00:00+00:00","ultimoAcceso":"2026-12-08T10:00:00+00:00"},""" +
        """"accessToken":"$access","refreshToken":"$refresh","expiresAt":"$expiresAt"},"meta":{}}"""

/** Forma real de `GET /api/cuentas/yo` (con un campo desconocido: la app lo ignora). */
fun cuentaJson(vararg roles: String) =
    """{"data":{"cuenta":{"id":"8b0c3a51-1111-4c8e-9f00-000000000001","email":"persona@example.com",""" +
        """"nombre":"Persona de prueba","roles":[${rolesJson(roles.toList())}],"estado":"Activa","vinculadaLocal":false,""" +
        """"fechaAlta":null,"ultimoAcceso":null,"campoNuevo":1}},"meta":{}}"""

fun problemJson(status: Int, detail: String) =
    """{"type":"about:blank","title":"Error","status":$status,"detail":"$detail"}"""
