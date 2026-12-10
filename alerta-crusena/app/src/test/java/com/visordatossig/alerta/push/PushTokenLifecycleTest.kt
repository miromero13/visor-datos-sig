package com.visordatossig.alerta.push

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.cuenta
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * S28: ciclo completo del token con un registrador falso de FCM: se registra al iniciar sesión y cuando FCM renueva el
 * token, y se da de baja al cerrar sesión o al eliminar la cuenta.
 */
class PushTokenLifecycleTest {

    private class FakeTokens(var token: String?) : PushTokenSource {
        override val available = true
        override suspend fun token(): String? = token
    }

    private class FakeScheduler : PushScheduler {
        var scheduled = 0
        var cancelled = 0
        override fun schedule() { scheduled++ }
        override fun cancel() { cancelled++ }
    }

    private val server = MockWebServer().apply { start() }
    private val api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(PushApi::class.java)
    private val session = MemorySessionStore()
    private val store = PushDeviceStore(MemoryStorage(), ApiJson)
    private val scheduler = FakeScheduler()
    private val tokens = FakeTokens("fcm-token-1")
    private val registrar = PushRegistrar(api, tokens, store, session, scheduler)

    @After
    fun tearDown() = server.shutdown()

    private fun dispositivo(status: Int) = MockResponse().setResponseCode(status).setBody(
        """{"data":{"id":"$DEVICE","plataforma":"Android","activo":true,"avisosPendientes":false},"meta":{}}"""
    )

    private fun signIn() = session.save(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano", "Cuadrilla")))

    @Test
    fun signInRegistersTokenRefreshReRegistersAndSignOutUnregisters() = runTest {
        registrar.scheduleSync()
        assertEquals("sin sesión no se encola nada", 0, scheduler.scheduled)

        signIn()
        registrar.scheduleSync()
        assertEquals(1, scheduler.scheduled)
        server.enqueue(dispositivo(201))
        assertTrue(registrar.register() is PushResult.Registered)
        assertTrue(server.takeRequest().body.readUtf8().contains("\"token\":\"fcm-token-1\""))

        // onNewToken encola el mismo trabajo; el registro manda el token nuevo y conserva el dispositivo.
        tokens.token = "fcm-token-2"
        server.enqueue(dispositivo(200))
        assertTrue(registrar.register() is PushResult.Registered)
        assertTrue(server.takeRequest().body.readUtf8().contains("\"token\":\"fcm-token-2\""))
        assertEquals(DEVICE, store.device.value?.id)

        server.enqueue(MockResponse().setResponseCode(204))
        assertEquals(DEVICE, registrar.unregisterForLogout())
        val delete = server.takeRequest()
        assertEquals("DELETE /api/push/dispositivos/$DEVICE", "${delete.method} ${delete.path}")
        assertNull(store.device.value)
        assertEquals(1, scheduler.cancelled)
    }

    @Test
    fun accountDeletionForgetsTheDeviceWithoutCallingTheApiAgain() = runTest {
        signIn()
        server.enqueue(dispositivo(201))
        registrar.register()
        server.takeRequest()

        // AuthRepository.deleteAccount: con el 204 borra la sesión y recién después olvida el dispositivo.
        session.clear()
        assertEquals(DEVICE, registrar.unregisterForLogout())
        assertNull(store.device.value)
        assertEquals(1, server.requestCount)
        assertEquals(1, scheduler.cancelled)
    }

    private companion object {
        const val DEVICE = "3fa85f64-5717-4562-b3fc-2c963f66afa6"
    }
}
