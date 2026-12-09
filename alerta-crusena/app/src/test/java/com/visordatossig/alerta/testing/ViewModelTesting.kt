package com.visordatossig.alerta.testing

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.RecordedRequest
import org.junit.rules.TestWatcher
import org.junit.runner.Description
import java.util.concurrent.ConcurrentLinkedQueue

/** Solo pruebas: `viewModelScope` corre sin hilo principal de Android (las respuestas llegan desde OkHttp). */
@OptIn(ExperimentalCoroutinesApi::class)
class MainDispatcherRule : TestWatcher() {
    override fun starting(description: Description) = Dispatchers.setMain(Dispatchers.Unconfined)
    override fun finished(description: Description) = Dispatchers.resetMain()
}

/** Espera (hasta 5 s reales) a que el estado cumpla [predicate]; las llamadas de red no usan tiempo virtual. */
fun <T> StateFlow<T>.awaitValue(predicate: (T) -> Boolean): T = runBlocking { withTimeout(5_000) { first(predicate) } }

/** Solo pruebas: respuestas por método y ruta (sin query); lo que no está registrado responde 404. */
class RoutingDispatcher : Dispatcher() {
    private val routes = mutableMapOf<String, ArrayDeque<MockResponse>>()
    val requests = ConcurrentLinkedQueue<RecordedRequest>()

    @Synchronized
    fun on(method: String, path: String, vararg responses: MockResponse) {
        routes.getOrPut("$method $path") { ArrayDeque() }.addAll(responses)
    }

    @Synchronized
    override fun dispatch(request: RecordedRequest): MockResponse {
        requests.add(request)
        val key = "${request.method} ${request.path!!.substringBefore('?')}"
        val queue = routes[key] ?: return MockResponse().setResponseCode(404)
        // La última respuesta se repite (pedidos que el ViewModel hace más de una vez).
        return if (queue.size > 1) queue.removeFirst() else queue.firstOrNull() ?: MockResponse().setResponseCode(404)
    }

    fun paths(method: String): List<String> = requests.filter { it.method == method }.map { it.path!! }
}
