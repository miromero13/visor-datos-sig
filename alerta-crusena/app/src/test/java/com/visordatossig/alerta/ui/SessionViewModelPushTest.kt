package com.visordatossig.alerta.ui

import com.visordatossig.alerta.auth.AuthRepository
import com.visordatossig.alerta.auth.GoogleIdTokenProvider
import com.visordatossig.alerta.auth.GoogleTokenResult
import com.visordatossig.alerta.config.AppConfig
import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.PushDeviceStore
import com.visordatossig.alerta.push.PushRegistrar
import com.visordatossig.alerta.push.PushScheduler
import com.visordatossig.alerta.push.PushTokenSource
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.awaitValue
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.testing.cuentaJson
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** PT-28: con sesión y FCM, la app registra el teléfono en `/api/push/dispositivos` (en segundo plano). */
class SessionViewModelPushTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private var scheduled = 0

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(store: MemorySessionStore, available: Boolean): SessionViewModel {
        val retrofit = apiRetrofit(server.url("/").toString(), OkHttpClient())
        val tokens = object : PushTokenSource {
            override val available = available
            override suspend fun token() = "fcm-token-1"
        }
        val scheduler = object : PushScheduler {
            override fun schedule() { scheduled++ }
            override fun cancel() = Unit
        }
        val registrar = PushRegistrar(retrofit.create(PushApi::class.java), tokens, PushDeviceStore(MemoryStorage(), ApiJson), store, scheduler)
        return SessionViewModel(
            AuthRepository(retrofit.create(AlertaAuthApi::class.java), retrofit.create(CuentasApi::class.java), store, ApiJson, registrar),
            GoogleIdTokenProvider { GoogleTokenResult.Cancelled },
            store,
            AppConfig("http://localhost/", null, "https://maps.devhooh.com/styles/bright.json"),
            registrar,
            NotificationRouter(),
        )
    }

    private fun session() = MemorySessionStore(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano")))

    @Test
    fun aSignedInAccountSchedulesThePushRegistration() {
        server.enqueue(MockResponse().setBody(cuentaJson("Ciudadano")))

        viewModel(session(), available = true).state.awaitValue { it is AppState.SignedIn }

        assertEquals(1, scheduled)
    }

    @Test
    fun withoutFirebaseNothingIsScheduled() {
        server.enqueue(MockResponse().setBody(cuentaJson("Ciudadano")))

        viewModel(session(), available = false).state.awaitValue { it is AppState.SignedIn }

        assertEquals(0, scheduled)
    }

    @Test
    fun signedOutNothingIsScheduled() {
        viewModel(MemorySessionStore(), available = true)

        assertEquals(0, scheduled)
        assertEquals(0, server.requestCount)
    }
}
