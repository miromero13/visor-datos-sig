package com.visordatossig.alerta.session

import android.content.Context
import com.google.crypto.tink.Aead
import com.google.crypto.tink.KeyTemplates
import com.google.crypto.tink.aead.AeadConfig
import com.google.crypto.tink.integration.android.AndroidKeysetManager

/** SharedPreferences privadas de la app; solo reciben texto cifrado por [TinkSessionCipher]. */
class SharedPreferencesStorage(context: Context, name: String = "alerta_session") : KeyValueStorage {
    private val prefs = context.applicationContext.getSharedPreferences(name, Context.MODE_PRIVATE)

    override fun get(key: String): String? = prefs.getString(key, null)

    override fun put(key: String, value: String) {
        prefs.edit().putString(key, value).commit()
    }

    override fun remove(key: String) {
        prefs.edit().remove(key).commit()
    }
}

/** AES-256-GCM de Tink; el keyset se guarda cifrado con una clave de Android Keystore que no sale del teléfono. */
class TinkSessionCipher(context: Context) : SessionCipher {
    private val appContext = context.applicationContext

    private val aead: Aead by lazy {
        AeadConfig.register()
        @Suppress("DEPRECATION")
        AndroidKeysetManager.Builder()
            .withSharedPref(appContext, "alerta_session_keyset", "alerta_session_keyset_prefs")
            .withKeyTemplate(KeyTemplates.get("AES256_GCM"))
            .withMasterKeyUri("android-keystore://alerta_session_master_key")
            .build()
            .keysetHandle
            .getPrimitive(Aead::class.java)
    }

    override fun encrypt(plaintext: ByteArray, associatedData: ByteArray): ByteArray = aead.encrypt(plaintext, associatedData)

    override fun decrypt(ciphertext: ByteArray, associatedData: ByteArray): ByteArray = aead.decrypt(ciphertext, associatedData)
}
