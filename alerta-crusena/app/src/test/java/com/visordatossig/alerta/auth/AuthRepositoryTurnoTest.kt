package com.visordatossig.alerta.auth

import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.turno.CierreDeTurno
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test

/** S29 · D1: «Cerrar sesión» termina el turno (con `turno: "fin"`) mientras la sesión todavía sirve. */
class AuthRepositoryTurnoTest {

    private lateinit var server: MockWebServer

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
    }

    @After
    fun tearDown() = server.shutdown()

    @Test
    fun signOutEndsTheShiftBeforeClearingTheSession() = runTest {
        val store = MemorySessionStore(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Cuadrilla")))
        var sessionDuringShiftEnd: ApiSession? = null
        var calls = 0
        val base = server.url("/").toString()
        val repository = AuthRepository(
            apiRetrofit(base, OkHttpClient()).create(AlertaAuthApi::class.java),
            apiRetrofit(base, OkHttpClient()).create(CuentasApi::class.java),
            store,
            ApiJson,
            turno = CierreDeTurno {
                calls++
                sessionDuringShiftEnd = store.current()
            },
        )
        server.enqueue(MockResponse().setResponseCode(204))

        repository.signOut()

        assertEquals(1, calls)
        assertEquals("acc-1", sessionDuringShiftEnd!!.accessToken)
        assertEquals("/api/auth/alerta/logout", server.takeRequest().path)
        assertNull(store.current())
    }
}
