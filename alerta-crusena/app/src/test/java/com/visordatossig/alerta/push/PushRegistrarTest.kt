package com.visordatossig.alerta.push

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.ApiMessages
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.testing.problemJson
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/** PT-28 / PT-47: registro del dispositivo en `/api/push/dispositivos` (backend/docs/notificaciones.md). */
class PushRegistrarTest {

    private class FakeTokens(override val available: Boolean = true, var token: String? = "fcm-token-1") : PushTokenSource {
        var calls = 0
        override suspend fun token(): String? { calls++; return token }
    }

    private class FakeScheduler : PushScheduler {
        var scheduled = 0
        var cancelled = 0
        override fun schedule() { scheduled++ }
        override fun cancel() { cancelled++ }
    }

    private lateinit var server: MockWebServer
    private lateinit var session: MemorySessionStore
    private lateinit var storage: MemoryStorage
    private lateinit var store: PushDeviceStore
    private lateinit var scheduler: FakeScheduler
    private lateinit var api: PushApi

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        session = MemorySessionStore(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano", "Validador")))
        storage = MemoryStorage()
        store = PushDeviceStore(storage, ApiJson)
        scheduler = FakeScheduler()
        api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(PushApi::class.java)
    }

    @After
    fun tearDown() = server.shutdown()

    private fun registrar(tokens: PushTokenSource = FakeTokens()) = PushRegistrar(api, tokens, store, session, scheduler)

    private fun dispositivo(status: Int = 201, avisos: Boolean = false, id: String = DEVICE) = MockResponse().setResponseCode(status).setBody(
        """{"data":{"id":"$id","plataforma":"Android","activo":true,"avisosPendientes":$avisos,"fechaRegistro":"2026-12-09T10:00:00+00:00"},"meta":{}}"""
    )

    private fun problem(status: Int, detail: String) =
        MockResponse().setResponseCode(status).setHeader("Content-Type", "application/problem+json").setBody(problemJson(status, detail))

    @Test
    fun withoutFirebaseNothingIsCalledAndTheStatusSaysSo() = runTest {
        val tokens = FakeTokens(available = false)
        val registrar = registrar(tokens)

        assertFalse(registrar.configured)
        assertEquals(PushResult.NotConfigured, registrar.register())
        registrar.scheduleSync()

        assertEquals(0, tokens.calls)
        assertEquals(0, scheduler.scheduled)
        assertEquals(0, server.requestCount)
        assertEquals("Avisos push no configurados", PushMessages.NOT_CONFIGURED)
    }

    @Test
    fun registersTheTokenAsAndroidWithoutPendingNoticesByDefault() = runTest {
        server.enqueue(dispositivo())

        val result = registrar().register()

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/push/dispositivos", request.path)
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("fcm-token-1", body["token"]!!.jsonPrimitive.content)
        assertEquals("Android", body["plataforma"]!!.jsonPrimitive.content)
        assertEquals(false, body["avisosPendientes"]!!.jsonPrimitive.boolean)
        assertEquals(DEVICE, (result as PushResult.Registered).device.id)
        assertEquals(PushDeviceStore.Device(DEVICE, ACCOUNT, false), store.device.value)
    }

    @Test
    fun aKnownTokenAnswering200KeepsTheSameDevice() = runTest {
        server.enqueue(dispositivo(status = 200))

        assertTrue(registrar().register() is PushResult.Registered)
        assertEquals(DEVICE, store.device.value!!.id)
    }

    @Test
    fun theValidatorOptInIsSentAndRememberedForLaterRefreshes() = runTest {
        server.enqueue(dispositivo(avisos = true))
        server.enqueue(dispositivo(status = 200, avisos = true))
        val registrar = registrar()

        registrar.register(avisosPendientes = true)
        // Un token nuevo (onNewToken) vuelve a registrar sin perder la elección del dispositivo.
        registrar.register()

        assertEquals(true, ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject["avisosPendientes"]!!.jsonPrimitive.boolean)
        assertEquals(true, ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject["avisosPendientes"]!!.jsonPrimitive.boolean)
        assertEquals(true, store.device.value!!.avisosPendientes)
    }

    @Test
    fun anotherAccountOnTheSamePhoneStartsWithoutTheOptIn() = runTest {
        store.save(PushDeviceStore.Device(DEVICE, "otra-cuenta", avisosPendientes = true))
        server.enqueue(dispositivo(status = 200))

        registrar().register()

        assertEquals(false, ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject["avisosPendientes"]!!.jsonPrimitive.boolean)
        assertEquals(PushDeviceStore.Device(DEVICE, ACCOUNT, false), store.device.value)
    }

    @Test
    fun withoutSessionNothingIsRegistered() = runTest {
        session.clear()
        val tokens = FakeTokens()
        val registrar = registrar(tokens)

        assertEquals(PushResult.NoSession, registrar.register())
        registrar.scheduleSync()

        assertEquals(0, server.requestCount)
        assertEquals(0, scheduler.scheduled)
    }

    @Test
    fun scheduleSyncWithSessionAndFirebaseQueuesTheWork() {
        registrar().scheduleSync()

        assertEquals(1, scheduler.scheduled)
    }

    @Test
    fun noTokenFromTheDeviceIsRetried() = runTest {
        val result = registrar(FakeTokens(token = null)).register()

        assertEquals(PushResult.Failed(PushMessages.NO_TOKEN, retry = true), result)
        assertEquals(0, server.requestCount)
        assertNull(store.device.value)
    }

    @Test
    fun rejectedTokenShowsTheApiMessageAndIsNotRetried() = runTest {
        server.enqueue(problem(400, "El token de notificaciones no es válido."))

        assertEquals(PushResult.Failed("El token de notificaciones no es válido.", retry = false), registrar().register())
        assertNull(store.device.value)
    }

    @Test
    fun serverErrorsAndTooManyRequestsAreRetried() = runTest {
        server.enqueue(problem(503, "Las notificaciones no están disponibles. Volvé a intentar en unos minutos."))
        server.enqueue(MockResponse().setResponseCode(429))
        val registrar = registrar()

        assertEquals(PushResult.Failed("Las notificaciones no están disponibles. Volvé a intentar en unos minutos.", retry = true), registrar.register())
        assertEquals(PushResult.Failed(ApiMessages.TOO_MANY, retry = true), registrar.register())
        assertNull(store.device.value)
    }

    @Test
    fun networkFailuresAreRetried() = runTest {
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(PushResult.Failed(ApiMessages.NETWORK, retry = true), registrar().register())
        assertNull(store.device.value)
    }

    @Test
    fun unregisterDeletesTheDeviceForgetsItAndReturnsItsIdForLogout() = runTest {
        store.save(PushDeviceStore.Device(DEVICE, ACCOUNT, avisosPendientes = true))
        server.enqueue(MockResponse().setResponseCode(204))

        val id = registrar().unregisterForLogout()

        val request = server.takeRequest()
        assertEquals("DELETE", request.method)
        assertEquals("/api/push/dispositivos/$DEVICE", request.path)
        assertEquals(DEVICE, id)
        assertNull(store.device.value)
        assertNull(storage.get(PushDeviceStore.KEY))
        assertEquals(1, scheduler.cancelled)
    }

    @Test
    fun unregisterWithoutNetworkStillForgetsTheDeviceAndReturnsItsId() = runTest {
        store.save(PushDeviceStore.Device(DEVICE, ACCOUNT, avisosPendientes = false))
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(DEVICE, registrar().unregisterForLogout())
        assertNull(store.device.value)
    }

    @Test
    fun unregisterAfterTheSessionIsGoneOnlyForgetsTheDevice() = runTest {
        store.save(PushDeviceStore.Device(DEVICE, ACCOUNT, avisosPendientes = false))
        session.clear()

        assertEquals(DEVICE, registrar().unregisterForLogout())
        assertNull(store.device.value)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun unregisterWithoutADeviceCallsNothing() = runTest {
        assertNull(registrar().unregisterForLogout())
        assertEquals(0, server.requestCount)
    }

    @Test
    fun theStoredDeviceSurvivesARestartAndCorruptDataIsDropped() {
        store.save(PushDeviceStore.Device(DEVICE, ACCOUNT, avisosPendientes = true))
        assertEquals(PushDeviceStore.Device(DEVICE, ACCOUNT, true), PushDeviceStore(storage, ApiJson).device.value)

        storage.put(PushDeviceStore.KEY, "{no es json")
        assertNull(PushDeviceStore(storage, ApiJson).device.value)
        assertNull(storage.get(PushDeviceStore.KEY))
    }

    private companion object {
        const val DEVICE = "dddddddd-0000-4000-8000-000000000001"
        const val ACCOUNT = "8b0c3a51-1111-4c8e-9f00-000000000001"
    }
}
