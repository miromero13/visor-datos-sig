package com.visordatossig.alerta.network

import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.problemJson
import com.visordatossig.alerta.testing.sesionJson
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

class AuthInterceptorTest {

    private lateinit var server: MockWebServer
    private lateinit var store: MemorySessionStore
    private lateinit var client: OkHttpClient
    private val clock = Clock.fixed(Instant.parse("2026-12-09T12:00:00Z"), ZoneOffset.UTC)

    @Before
    fun setUp() {
        server = MockWebServer().apply { start() }
        store = MemorySessionStore()
        val plain = OkHttpClient.Builder().readTimeout(5, TimeUnit.SECONDS).build()
        val authApi = apiRetrofit(server.url("/").toString(), plain).create(AlertaAuthApi::class.java)
        client = plain.newBuilder().addInterceptor(AuthInterceptor(store, TokenRefresher(authApi, store), clock)).build()
    }

    @After
    fun tearDown() = server.shutdown()

    private fun get() = client.newCall(Request.Builder().url(server.url("/api/cuentas/yo")).build()).execute()

    private fun session(access: String, refresh: String, expiresAt: String = "2026-12-09T12:15:00+00:00") =
        ApiSession(access, refresh, expiresAt, null)

    private fun jsonBody(request: RecordedRequest): Map<String, String> =
        ApiJson.parseToJsonElement(request.body.readUtf8()).jsonObject.mapValues { it.value.jsonPrimitive.content }

    @Test
    fun withoutSessionNoAuthorizationHeaderIsSent() {
        server.enqueue(MockResponse().setResponseCode(401))

        get().use { assertEquals(401, it.code) }

        assertNull(server.takeRequest().getHeader("Authorization"))
        assertEquals(1, server.requestCount)
    }

    @Test
    fun addsTheBearerToken() {
        store.save(session("acc-1", "ref-1"))
        server.enqueue(MockResponse().setBody("{}"))

        get().use { assertEquals(200, it.code) }

        assertEquals("Bearer acc-1", server.takeRequest().getHeader("Authorization"))
        assertEquals(1, server.requestCount)
    }

    @Test
    fun after401RefreshesOnceAndRetriesWithTheNewToken() {
        store.save(session("acc-1", "ref-1"))
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(MockResponse().setBody(sesionJson("acc-2", "ref-2", expiresAt = "2026-12-09T12:30:00+00:00")))
        server.enqueue(MockResponse().setBody("{}"))

        get().use { assertEquals(200, it.code) }

        assertEquals("Bearer acc-1", server.takeRequest().getHeader("Authorization"))
        val refresh = server.takeRequest()
        assertEquals("POST", refresh.method)
        assertEquals("/api/auth/alerta/refresh", refresh.path)
        assertNull(refresh.getHeader("Authorization"))
        assertEquals(mapOf("refreshToken" to "ref-1"), jsonBody(refresh))
        assertEquals("Bearer acc-2", server.takeRequest().getHeader("Authorization"))
        assertEquals("acc-2", store.current()!!.accessToken)
        assertEquals("ref-2", store.current()!!.refreshToken)
        assertEquals(3, server.requestCount)
    }

    @Test
    fun aSecond401AfterRefreshIsReturnedWithoutLooping() {
        store.save(session("acc-1", "ref-1"))
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(MockResponse().setBody(sesionJson("acc-2", "ref-2")))
        server.enqueue(MockResponse().setResponseCode(401))

        get().use { assertEquals(401, it.code) }

        assertEquals(3, server.requestCount)
    }

    @Test
    fun rejectedRefreshClearsTheSessionAndReturnsTheOriginal401() {
        store.save(session("acc-1", "ref-1"))
        server.enqueue(MockResponse().setResponseCode(401).setBody(problemJson(401, "original")))
        server.enqueue(MockResponse().setResponseCode(401).setBody(problemJson(401, "Tu sesión venció. Ingresá de nuevo.")))

        get().use {
            assertEquals(401, it.code)
            assertEquals(problemJson(401, "original"), it.body!!.string())
        }

        assertNull(store.current())
        assertEquals(2, server.requestCount)
    }

    @Test
    fun refreshServerErrorKeepsTheSession() {
        store.save(session("acc-1", "ref-1"))
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(MockResponse().setResponseCode(503))

        get().use { assertEquals(401, it.code) }

        assertEquals("acc-1", store.current()!!.accessToken)
        assertEquals(2, server.requestCount)
    }

    @Test
    fun tokenAboutToExpireIsRefreshedBeforeSending() {
        store.save(session("acc-1", "ref-1", expiresAt = "2026-12-09T12:00:10+00:00"))
        server.enqueue(MockResponse().setBody(sesionJson("acc-2", "ref-2", expiresAt = "2026-12-09T12:15:00+00:00")))
        server.enqueue(MockResponse().setBody("{}"))

        get().use { assertEquals(200, it.code) }

        assertEquals("/api/auth/alerta/refresh", server.takeRequest().path)
        assertEquals("Bearer acc-2", server.takeRequest().getHeader("Authorization"))
        assertEquals(2, server.requestCount)
    }

    @Test
    fun concurrent401sShareASingleRefresh() {
        store.save(session("acc-1", "ref-1"))
        val refreshes = AtomicInteger()
        val parallel = 4
        val allArrived = CountDownLatch(parallel)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.path == "/api/auth/alerta/refresh" -> {
                    refreshes.incrementAndGet()
                    MockResponse().setBody(sesionJson("acc-2", "ref-2"))
                }
                request.getHeader("Authorization") == "Bearer acc-1" -> {
                    allArrived.countDown()
                    allArrived.await(5, TimeUnit.SECONDS)
                    MockResponse().setResponseCode(401)
                }
                else -> MockResponse().setBody("{}")
            }
        }
        val pool = Executors.newFixedThreadPool(parallel)
        try {
            val codes = (1..parallel).map { pool.submit<Int> { get().use { it.code } } }.map { it.get(10, TimeUnit.SECONDS) }
            assertEquals(List(parallel) { 200 }, codes)
        } finally {
            pool.shutdownNow()
        }
        assertEquals(1, refreshes.get())
        assertEquals("acc-2", store.current()!!.accessToken)
    }
}
