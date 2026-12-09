package com.visordatossig.alerta.push

import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.awaitValue
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.testing.problemJson
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Before
import org.junit.Rule
import org.junit.Test

/** PT-47: la persona validadora activa en el teléfono el aviso de cada reporte pendiente. */
class PushSettingsViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private lateinit var server: MockWebServer
    private lateinit var store: PushDeviceStore

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        store = PushDeviceStore(MemoryStorage(), ApiJson)
    }

    @After
    fun tearDown() = server.shutdown()

    private fun viewModel(available: Boolean = true): PushSettingsViewModel {
        val tokens = object : PushTokenSource {
            override val available = available
            override suspend fun token() = "fcm-token-1"
        }
        val scheduler = object : PushScheduler {
            override fun schedule() = Unit
            override fun cancel() = Unit
        }
        val session = MemorySessionStore(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano", "Validador")))
        val api = apiRetrofit(server.url("/").toString(), OkHttpClient()).create(PushApi::class.java)
        return PushSettingsViewModel(PushRegistrar(api, tokens, store, session, scheduler))
    }

    private fun dispositivo(avisos: Boolean) = MockResponse().setResponseCode(200).setBody(
        """{"data":{"id":"$DEVICE","plataforma":"Android","activo":true,"avisosPendientes":$avisos,"fechaRegistro":"2026-12-09T10:00:00+00:00"},"meta":{}}"""
    )

    @Test
    fun turningOnPendingReportNoticesRegistersThePhoneWithTheOptIn() {
        server.enqueue(dispositivo(avisos = true))
        val vm = viewModel()

        vm.setAvisosPendientes(true)

        val ui = vm.ui.awaitValue { !it.working && it.message != null }
        val body = ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
        assertEquals(true, body["avisosPendientes"]!!.jsonPrimitive.boolean)
        assertEquals(PushMessages.PENDIENTES_ON, ui.message)
        assertEquals(true, vm.device.value!!.avisosPendientes)
    }

    @Test
    fun turningThemOffSendsFalse() {
        server.enqueue(dispositivo(avisos = false))
        val vm = viewModel()

        vm.setAvisosPendientes(false)

        assertEquals(PushMessages.PENDIENTES_OFF, vm.ui.awaitValue { !it.working && it.message != null }.message)
        assertEquals(false, ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject["avisosPendientes"]!!.jsonPrimitive.boolean)
    }

    @Test
    fun aRejectedRegistrationShowsTheApiMessageAndKeepsTheChoice() {
        server.enqueue(
            MockResponse().setResponseCode(400).setHeader("Content-Type", "application/problem+json")
                .setBody(problemJson(400, "El token de notificaciones no es válido."))
        )
        val vm = viewModel()

        vm.setAvisosPendientes(true)

        assertEquals("El token de notificaciones no es válido.", vm.ui.awaitValue { !it.working && it.message != null }.message)
        assertEquals(null, vm.device.value)
    }

    @Test
    fun withoutFirebaseNothingIsSent() {
        val vm = viewModel(available = false)

        vm.setAvisosPendientes(true)

        assertFalse(vm.configured)
        assertEquals(PushMessages.NOT_CONFIGURED, vm.ui.awaitValue { it.message != null }.message)
        assertEquals(0, server.requestCount)
    }

    private companion object {
        const val DEVICE = "dddddddd-0000-4000-8000-000000000001"
    }
}
