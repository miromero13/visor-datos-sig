package com.visordatossig.alerta.session

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.testing.FakeCipher
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.cuenta
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Clock
import java.time.Duration
import java.time.Instant
import java.time.ZoneOffset

class EncryptedSessionStoreTest {

    private val session = ApiSession("access-1", "refresh-1", "2026-12-09T12:00:00+00:00", cuenta("Ciudadano", "Cuadrilla"))

    @Test
    fun savedSessionSurvivesANewStoreInstance() {
        val storage = MemoryStorage()
        EncryptedSessionStore(storage, FakeCipher(), ApiJson).save(session)

        val reopened = EncryptedSessionStore(storage, FakeCipher(), ApiJson)

        assertEquals(session, reopened.current())
        assertEquals(session, reopened.session.value)
    }

    @Test
    fun storedValueIsCiphertextNotTheTokens() {
        val storage = MemoryStorage()
        EncryptedSessionStore(storage, FakeCipher(), ApiJson).save(session)

        assertEquals(setOf(EncryptedSessionStore.KEY), storage.values.keys)
        val stored = storage.values.getValue(EncryptedSessionStore.KEY)
        assertFalse(stored.contains("access-1"))
        assertFalse(stored.contains("refresh-1"))
        assertFalse(stored.contains("persona@example.com"))
    }

    @Test
    fun saveEmitsTheNewSession() {
        val store = EncryptedSessionStore(MemoryStorage(), FakeCipher(), ApiJson)
        assertNull(store.session.value)

        store.save(session)

        assertEquals(session, store.session.value)
    }

    @Test
    fun clearRemovesStoredValueAndEmitsNull() {
        val storage = MemoryStorage()
        val store = EncryptedSessionStore(storage, FakeCipher(), ApiJson)
        store.save(session)

        store.clear()

        assertNull(store.current())
        assertNull(store.session.value)
        assertTrue(storage.values.isEmpty())
        assertNull(EncryptedSessionStore(storage, FakeCipher(), ApiJson).current())
    }

    @Test
    fun undecodableValueIsDiscardedAndThereIsNoSession() {
        val storage = MemoryStorage()
        storage.put(EncryptedSessionStore.KEY, "no-es-base64-válido!!")

        val store = EncryptedSessionStore(storage, FakeCipher(), ApiJson)

        assertNull(store.current())
        assertTrue(storage.values.isEmpty())
    }

    @Test
    fun valueFromAnotherKeyIsDiscarded() {
        val storage = MemoryStorage()
        EncryptedSessionStore(storage, FakeCipher(0x5A), ApiJson).save(session)

        val store = EncryptedSessionStore(storage, FakeCipher(0x33), ApiJson)

        assertNull(store.current())
        assertTrue(storage.values.isEmpty())
    }

    @Test
    fun expiresWithinUsesTheServerExpiry() {
        val clock = Clock.fixed(Instant.parse("2026-12-09T11:59:40Z"), ZoneOffset.UTC)
        assertTrue(session.expiresWithin(clock, Duration.ofSeconds(30)))
        assertFalse(session.expiresWithin(clock, Duration.ofSeconds(10)))
        assertFalse(session.copy(expiresAt = null).expiresWithin(clock, Duration.ofSeconds(30)))
        assertFalse(session.copy(expiresAt = "no-es-fecha").expiresWithin(clock, Duration.ofSeconds(30)))
    }
}
