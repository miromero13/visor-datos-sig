package com.visordatossig.alerta.ui

import com.visordatossig.alerta.auth.AccountDeletionMessages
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
import com.visordatossig.alerta.testing.problemJson
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** «Eliminar mi cuenta» en la app (Play: eliminación dentro de la app; `DELETE /api/cuentas/yo`, D19). */
class SessionViewModelAccountDeletionTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private val store = MemorySessionStore(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano")))

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(): SessionViewModel {
        val retrofit = apiRetrofit(server.url("/").toString(), OkHttpClient())
        val tokens = object : PushTokenSource {
            override val available = false
            override suspend fun token(): String? = null
        }
        val scheduler = object : PushScheduler {
            override fun schedule() = Unit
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

    private fun signedIn(): SessionViewModel {
        server.enqueue(MockResponse().setBody(cuentaJson("Ciudadano")))
        return viewModel().also { vm -> vm.state.awaitValue { it is AppState.SignedIn } }
    }

    @Test
    fun deletingTheAccountSignsOutWithTheConfirmation() {
        val vm = signedIn()
        server.enqueue(MockResponse().setResponseCode(204))

        vm.deleteAccount()

        val state = vm.state.awaitValue { it is AppState.SignedOut }
        assertEquals(AppState.SignedOut(AccountDeletionMessages.DELETED), state)
        assertNull(store.current())
        assertEquals(AccountDeletionUi(), vm.deletion.value)
    }

    @Test
    fun aRejectedDeletionKeepsTheSessionAndShowsWhy() {
        val vm = signedIn()
        val detail = "No podés eliminar la cuenta de la última persona administradora activa."
        server.enqueue(MockResponse().setResponseCode(409).setHeader("Content-Type", "application/problem+json").setBody(problemJson(409, detail)))

        vm.deleteAccount()

        val deletion = vm.deletion.awaitValue { it.error != null }
        assertEquals(detail, deletion.error)
        assertFalse(deletion.deleting)
        assertTrue(vm.state.value is AppState.SignedIn)
        assertEquals("acc-1", store.current()!!.accessToken)

        vm.dismissDeletionError()
        assertNull(vm.deletion.value.error)
    }
}
