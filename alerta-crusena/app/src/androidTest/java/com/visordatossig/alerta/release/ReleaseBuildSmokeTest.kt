package com.visordatossig.alerta.release

import androidx.activity.compose.setContent
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.MainActivity
import com.visordatossig.alerta.map.AlertaMap
import com.visordatossig.alerta.map.MapDefaults
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.session.EncryptedSessionStore
import com.visordatossig.alerta.session.SharedPreferencesStorage
import com.visordatossig.alerta.session.TinkSessionCipher
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import java.util.concurrent.atomic.AtomicInteger

/**
 * Humo del release (T32): con `-Palerta.testBuildType=minified` corre sobre el código minificado con R8, igual que el
 * AAB de Play. Cubre lo que R8 suele romper por reflexión o JNI: el grafo de Hilt al abrir la app, Tink con Android
 * Keystore, Retrofit + kotlinx.serialization con tipos genéricos y MapLibre Native (callbacks desde C++). Con la
 * compilación debug también pasa. Sin datos reales: la respuesta de la API es local y el mapa es el estilo público.
 */
@RunWith(AndroidJUnit4::class)
class ReleaseBuildSmokeTest {

    @get:Rule
    val compose = createAndroidComposeRule<MainActivity>()

    private val context get() = InstrumentationRegistry.getInstrumentation().targetContext

    @After
    fun cleanUp() {
        context.deleteSharedPreferences(PREFS)
    }

    @Test
    fun theAppOpensOnTheSignInScreen() {
        compose.waitUntil(TIMEOUT_MS) { compose.onAllNodesWithText("Ingresá con Google").fetchSemanticsNodes().isNotEmpty() }
        compose.onNodeWithText("Alerta Cruceña").assertExists()
    }

    @Test
    fun theSessionIsEncryptedWithTinkAndReadBack() {
        val session = ApiSession("acceso", "renovacion", "2099-01-01T00:00:00+00:00", null)
        val storage = SharedPreferencesStorage(context, PREFS)

        EncryptedSessionStore(storage, TinkSessionCipher(context), ApiJson).save(session)

        val stored = storage.get(EncryptedSessionStore.KEY)!!
        assertEquals(false, stored.contains("acceso"))
        assertEquals(session, EncryptedSessionStore(storage, TinkSessionCipher(context), ApiJson).current())
        EncryptedSessionStore(storage, TinkSessionCipher(context), ApiJson).clear()
        assertNull(storage.get(EncryptedSessionStore.KEY))
    }

    @Test
    fun retrofitReadsAGenericApiEnvelope() = runBlocking {
        val body = """{"data":{"cuenta":{"id":"8b0c3a51-1111-4c8e-9f00-000000000001","roles":["Ciudadano","Validador"],""" +
            """"estado":"Activa","campoNuevo":1}},"meta":{}}"""
        val client = OkHttpClient.Builder().addInterceptor { chain ->
            Response.Builder()
                .request(chain.request())
                .protocol(Protocol.HTTP_1_1)
                .code(200)
                .message("OK")
                .body(body.toResponseBody("application/json".toMediaType()))
                .build()
        }.build()

        val response = apiRetrofit("https://api-alerta.devhooh.com/", client).create(CuentasApi::class.java).yo()

        assertEquals(listOf("Ciudadano", "Validador"), response.body()!!.data.cuenta.roles)
    }

    @Test
    fun mapLibreLoadsTheStyleAndCallsBackFromNativeCode() {
        val idle = AtomicInteger()
        compose.activityRule.scenario.onActivity { activity ->
            activity.setContent {
                AlertaMap(styleUrl = BuildConfig.MAP_STYLE_URL, onCameraIdle = { _, _ -> idle.incrementAndGet() })
            }
        }
        compose.waitUntil(MAP_TIMEOUT_MS) { idle.get() > 0 }
        // El estilo y sus capas se cargan en segundo plano: si R8 rompe un callback de C++ la app se cae en este rato.
        Thread.sleep(STYLE_SETTLE_MS)
        compose.onNodeWithText(MapDefaults.ATTRIBUTION).assertExists()
        compose.onNodeWithText(MAP_FAILED).assertDoesNotExist()
    }

    private companion object {
        const val PREFS = "alerta_smoke_test"
        const val TIMEOUT_MS = 15_000L
        const val MAP_TIMEOUT_MS = 30_000L
        const val STYLE_SETTLE_MS = 5_000L
        const val MAP_FAILED = "No pudimos cargar el mapa. Revisá tu conexión y volvé a abrir la app."
    }
}
