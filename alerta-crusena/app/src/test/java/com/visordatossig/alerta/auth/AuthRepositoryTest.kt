package com.visordatossig.alerta.auth

import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.AuthInterceptor
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.TokenRefresher
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.testing.cuentaJson
import com.visordatossig.alerta.testing.problemJson
import com.visordatossig.alerta.testing.sesionJson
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
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.TimeUnit

class AuthRepositoryTest {

    private lateinit var server: MockWebServer
    private lateinit var store: MemorySessionStore
    private lateinit var repository: AuthRepository

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        store = MemorySessionStore()
        val base = server.url("/").toString()
        val plain = OkHttpClient.Builder().readTimeout(5, TimeUnit.SECONDS).build()
        val authApi = apiRetrofit(base, plain).create(AlertaAuthApi::class.java)
        val authed = plain.newBuilder().addInterceptor(AuthInterceptor(store, TokenRefresher(authApi, store))).build()
        val cuentasApi = apiRetrofit(base, authed).create(CuentasApi::class.java)
        repository = AuthRepository(authApi, cuentasApi, store, ApiJson)
    }

    @After
    fun tearDown() = server.shutdown()

    private fun problem(status: Int, detail: String) = MockResponse()
        .setResponseCode(status)
        .setHeader("Content-Type", "application/problem+json")
        .setBody(problemJson(status, detail))

    private fun savedSession() = ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta("Ciudadano"))

    @Test
    fun googleSignInSendsTheIdTokenAndStoresTheApiSession() = runTest {
        server.enqueue(MockResponse().setBody(sesionJson("acc-1", "ref-1", listOf("Ciudadano", "Validador"))))

        val result = repository.signInWithGoogle("google-id-token")

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/auth/google", request.path)
        assertNull(request.getHeader("Authorization"))
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("google-id-token", body["idToken"]!!.jsonPrimitive.content)
        assertTrue(body["rememberMe"]!!.jsonPrimitive.boolean)

        assertEquals(listOf("Ciudadano", "Validador"), (result as AuthResult.Success).cuenta.roles)
        val saved = store.current()!!
        assertEquals("acc-1", saved.accessToken)
        assertEquals("ref-1", saved.refreshToken)
        assertEquals("2099-01-01T00:00:00+00:00", saved.expiresAt)
        assertEquals(result.cuenta, saved.cuenta)
        assertEquals(1, server.requestCount)
    }

    @Test
    fun rejectedGoogleTokenShowsTheApiMessageAndStoresNothing() = runTest {
        server.enqueue(problem(401, "No pudimos validar tu inicio de sesión con Google. Volvé a intentar."))

        val result = repository.signInWithGoogle("malo")

        assertEquals(
            AuthResult.Failure(FailureKind.Unauthorized, "No pudimos validar tu inicio de sesión con Google. Volvé a intentar."),
            result,
        )
        assertNull(store.current())
        assertEquals(0, store.saves)
    }

    @Test
    fun suspendedAccountIsForbiddenOnSignIn() = runTest {
        server.enqueue(problem(403, "Tu cuenta de Alerta Cruceña está suspendida."))

        assertEquals(
            AuthResult.Failure(FailureKind.Forbidden, "Tu cuenta de Alerta Cruceña está suspendida."),
            repository.signInWithGoogle("token"),
        )
        assertNull(store.current())
    }

    @Test
    fun serverErrorWithoutBodyUsesTheGenericMessage() = runTest {
        server.enqueue(MockResponse().setResponseCode(503))

        assertEquals(AuthResult.Failure(FailureKind.Server, AuthMessages.SERVER), repository.signInWithGoogle("token"))
        assertNull(store.current())
    }

    @Test
    fun networkFailureDuringSignIn() = runTest {
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(AuthResult.Failure(FailureKind.Network, AuthMessages.NETWORK), repository.signInWithGoogle("token"))
        assertNull(store.current())
    }

    @Test
    fun currentAccountReadsRolesWithBearerAndUpdatesTheCachedCopy() = runTest {
        store.save(savedSession())
        server.enqueue(MockResponse().setBody(cuentaJson("Ciudadano", "Cuadrilla")))

        val result = repository.currentAccount()

        val request = server.takeRequest()
        assertEquals("GET", request.method)
        assertEquals("/api/cuentas/yo", request.path)
        assertEquals("Bearer acc-1", request.getHeader("Authorization"))
        assertEquals(listOf("Ciudadano", "Cuadrilla"), (result as AuthResult.Success).cuenta.roles)
        assertEquals(listOf("Ciudadano", "Cuadrilla"), store.current()!!.cuenta!!.roles)
        assertEquals("acc-1", store.current()!!.accessToken)
        assertEquals("ref-1", store.current()!!.refreshToken)
    }

    @Test
    fun suspendedOnCurrentAccountClearsTheSession() = runTest {
        store.save(savedSession())
        server.enqueue(problem(403, "Tu cuenta de Alerta Cruceña está suspendida."))

        val result = repository.currentAccount()

        assertEquals(AuthResult.Failure(FailureKind.Forbidden, "Tu cuenta de Alerta Cruceña está suspendida."), result)
        assertNull(store.current())
    }

    @Test
    fun expiredSessionThatCannotBeRenewedClearsTheSession() = runTest {
        store.save(savedSession())
        server.enqueue(problem(401, "Tu sesión venció. Ingresá de nuevo."))
        server.enqueue(problem(401, "Tu sesión venció. Ingresá de nuevo."))

        val result = repository.currentAccount()

        assertEquals(AuthResult.Failure(FailureKind.Unauthorized, "Tu sesión venció. Ingresá de nuevo."), result)
        assertNull(store.current())
        assertEquals("/api/cuentas/yo", server.takeRequest().path)
        assertEquals("/api/auth/alerta/refresh", server.takeRequest().path)
    }

    @Test
    fun serverErrorOnCurrentAccountKeepsTheSessionAndShowsTheCachedAccount() = runTest {
        val saved = savedSession()
        store.save(saved)
        server.enqueue(problem(503, "El servicio de cuentas no está disponible. Volvé a intentar en unos minutos."))

        val result = repository.currentAccount()

        assertEquals(AuthResult.Offline(saved.cuenta!!, "El servicio de cuentas no está disponible. Volvé a intentar en unos minutos."), result)
        assertEquals(saved, store.current())
    }

    @Test
    fun offlineWithCachedAccountShowsTheCachedCopy() = runTest {
        val saved = savedSession()
        store.save(saved)
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(AuthResult.Offline(saved.cuenta!!, AuthMessages.OFFLINE_CACHED), repository.currentAccount())
        assertEquals(saved, store.current())
    }

    @Test
    fun offlineWithoutCachedAccountIsANetworkFailureAndKeepsTheSession() = runTest {
        store.save(ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", null))
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(AuthResult.Failure(FailureKind.Network, AuthMessages.NETWORK), repository.currentAccount())
        assertEquals("acc-1", store.current()!!.accessToken)
    }

    @Test
    fun currentAccountWithoutSessionDoesNotCallTheApi() = runTest {
        assertEquals(AuthResult.Failure(FailureKind.Unauthorized, AuthMessages.SESSION_EXPIRED), repository.currentAccount())
        assertEquals(0, server.requestCount)
    }

    private fun withPush(push: com.visordatossig.alerta.push.PushUnregistration): AuthRepository {
        val base = server.url("/").toString()
        val plain = OkHttpClient.Builder().readTimeout(5, TimeUnit.SECONDS).build()
        val authApi = apiRetrofit(base, plain).create(AlertaAuthApi::class.java)
        val authed = plain.newBuilder().addInterceptor(AuthInterceptor(store, TokenRefresher(authApi, store))).build()
        return AuthRepository(authApi, apiRetrofit(base, authed).create(CuentasApi::class.java), store, ApiJson, push)
    }

    @Test
    fun deleteAccountCallsTheApiThenForgetsTheSessionAndThePushDevice() = runTest {
        var sessionDuringPush: ApiSession? = savedSession()
        var pushCalls = 0
        val repository = withPush { pushCalls++; sessionDuringPush = store.current(); null }
        store.save(savedSession())
        server.enqueue(MockResponse().setResponseCode(204))

        val result = repository.deleteAccount()

        assertEquals(AccountDeletion.Deleted, result)
        val request = server.takeRequest()
        assertEquals("DELETE", request.method)
        assertEquals("/api/cuentas/yo", request.path)
        assertEquals("Bearer acc-1", request.getHeader("Authorization"))
        assertNull(store.current())
        // La API ya borró los dispositivos de la cuenta: el teléfono solo olvida el suyo, sin otra llamada.
        assertEquals(1, pushCalls)
        assertNull(sessionDuringPush)
        assertEquals(1, server.requestCount)
    }

    @Test
    fun theLastAdministratorKeepsTheAccountAndSeesTheApiMessage() = runTest {
        var pushCalls = 0
        val repository = withPush { pushCalls++; null }
        store.save(savedSession())
        val detail = "No podés eliminar la cuenta de la última persona administradora activa."
        server.enqueue(problem(409, detail))

        assertEquals(AccountDeletion.Failed(detail), repository.deleteAccount())
        assertEquals("acc-1", store.current()!!.accessToken)
        assertEquals(0, pushCalls)
    }

    @Test
    fun withoutNetworkTheAccountIsNotDeletedAndTheSessionStays() = runTest {
        var pushCalls = 0
        val repository = withPush { pushCalls++; null }
        store.save(savedSession())
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        assertEquals(AccountDeletion.Failed(AuthMessages.NETWORK), repository.deleteAccount())
        assertEquals("acc-1", store.current()!!.accessToken)
        assertEquals(0, pushCalls)
    }

    @Test
    fun aServerErrorWithoutDetailSaysToTryAgain() = runTest {
        store.save(savedSession())
        server.enqueue(MockResponse().setResponseCode(503))

        assertEquals(AccountDeletion.Failed(AccountDeletionMessages.FAILED), withPush { null }.deleteAccount())
        assertEquals("acc-1", store.current()!!.accessToken)
    }

    @Test
    fun signOutRevokesOnTheApiAndClearsLocally() = runTest {
        store.save(savedSession())
        server.enqueue(MockResponse().setResponseCode(204))

        repository.signOut()

        val request = server.takeRequest()
        assertEquals("POST", request.method)
        assertEquals("/api/auth/alerta/logout", request.path)
        assertEquals("Bearer acc-1", request.getHeader("Authorization"))
        assertEquals("ref-1", ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject["refreshToken"]!!.jsonPrimitive.content)
        assertNull(store.current())
    }

    @Test
    fun signOutWithoutPushDeviceSendsNoDeviceId() = runTest {
        store.save(savedSession())
        server.enqueue(MockResponse().setResponseCode(204))

        repository.signOut()

        val body = ApiJson.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
        assertEquals(setOf("refreshToken"), body.keys)
    }

    @Test
    fun signOutUnregistersThePushDeviceWithTheSessionAndSendsItsIdToLogout() = runTest {
        var sessionDuringUnregister: ApiSession? = null
        val push = com.visordatossig.alerta.push.PushUnregistration {
            sessionDuringUnregister = store.current()
            "dddddddd-0000-4000-8000-000000000001"
        }
        val base = server.url("/").toString()
        val authApi = apiRetrofit(base, OkHttpClient()).create(AlertaAuthApi::class.java)
        val withPush = AuthRepository(authApi, apiRetrofit(base, OkHttpClient()).create(CuentasApi::class.java), store, ApiJson, push)
        store.save(savedSession())
        server.enqueue(MockResponse().setResponseCode(204))

        withPush.signOut()

        assertEquals("acc-1", sessionDuringUnregister!!.accessToken)
        val request = server.takeRequest()
        assertEquals("/api/auth/alerta/logout", request.path)
        assertEquals("Bearer acc-1", request.getHeader("Authorization"))
        val body = ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject
        assertEquals("ref-1", body["refreshToken"]!!.jsonPrimitive.content)
        assertEquals("dddddddd-0000-4000-8000-000000000001", body["idDispositivo"]!!.jsonPrimitive.content)
        assertNull(store.current())
    }

    @Test
    fun signOutWithoutSessionStillForgetsThePushDevice() = runTest {
        var called = 0
        val base = server.url("/").toString()
        val withPush = AuthRepository(
            apiRetrofit(base, OkHttpClient()).create(AlertaAuthApi::class.java),
            apiRetrofit(base, OkHttpClient()).create(CuentasApi::class.java),
            store,
            ApiJson,
            com.visordatossig.alerta.push.PushUnregistration { called++; null },
        )

        withPush.signOut()

        assertEquals(1, called)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun signOutWithoutNetworkStillClearsLocally() = runTest {
        store.save(savedSession())
        server.enqueue(MockResponse().setSocketPolicy(SocketPolicy.DISCONNECT_AT_START))

        repository.signOut()

        assertNull(store.current())
    }
}
