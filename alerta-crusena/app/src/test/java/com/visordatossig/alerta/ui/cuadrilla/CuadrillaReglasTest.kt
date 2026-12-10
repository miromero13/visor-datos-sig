package com.visordatossig.alerta.ui.cuadrilla

import com.visordatossig.alerta.cuadrilla.ExecutionResult
import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.network.OrdenCuadrilla
import com.visordatossig.alerta.report.QueueState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** S22 (T45c): reglas compartidas por «Turno en una pantalla» y «Manos libres». */
class CuadrillaReglasTest {

    // --- Mantener para cerrar (1,2 s) ---

    @Test
    fun `soltar antes de 1,2 s no cierra y vuelve a cero`() {
        val pressed = MantenerParaCerrar().presionar(1_000, habilitado = true)
        assertTrue(pressed.manteniendo)
        assertEquals(0.5f, pressed.avance(1_600), 0.001f)

        val released = pressed.soltar(2_199)
        assertFalse(released.confirmado)
        assertFalse(released.manteniendo)
        assertEquals(0f, released.avance(5_000), 0.001f)
    }

    @Test
    fun `mantener 1,2 s cierra una sola vez`() {
        val pressed = MantenerParaCerrar().presionar(1_000, habilitado = true)
        assertFalse(pressed.actualizar(2_199).confirmado)

        val done = pressed.actualizar(2_200)
        assertTrue(done.confirmado)
        assertFalse(done.manteniendo)
        assertEquals(1f, done.avance(9_000), 0.001f)
        // Volver a presionar o soltar no reinicia ni repite el cierre.
        assertEquals(done, done.presionar(3_000, habilitado = true))
        assertEquals(done, done.soltar(3_100))
    }

    @Test
    fun `soltar justo al cumplir el tiempo tambien cierra`() {
        val released = MantenerParaCerrar().presionar(0, habilitado = true).soltar(MantenerParaCerrar.DURACION_MS)
        assertTrue(released.confirmado)
    }

    @Test
    fun `deshabilitado no arranca`() {
        val state = MantenerParaCerrar().presionar(0, habilitado = false)
        assertFalse(state.manteniendo)
        assertFalse(state.actualizar(5_000).confirmado)
        assertEquals(0f, state.avance(5_000), 0.001f)
    }

    // --- Validación del resultado y la observación ---

    @Test
    fun `sin resultado falta elegirlo`() {
        val form = ExecutionFormUi(order = order("a"))
        assertEquals(listOf(Faltante.Resultado), ReglasEjecucion.faltantes(form))
        assertEquals("Falta: elegir el resultado.", ReglasEjecucion.textoFaltantes(ReglasEjecucion.faltantes(form)))
    }

    @Test
    fun `cualquier resultado alcanza, Observado sin texto tambien porque la API no exige observacion`() {
        ExecutionResult.entries.forEach { r ->
            val form = ExecutionFormUi(order = order("a"), resultado = r)
            assertEquals(emptyList<Faltante>(), ReglasEjecucion.faltantes(form))
            assertNull(ReglasEjecucion.textoFaltantes(ReglasEjecucion.faltantes(form)))
        }
    }

    @Test
    fun `la foto en preparacion bloquea el cierre`() {
        val form = ExecutionFormUi(order = order("a"), processingPhoto = true)
        assertEquals(listOf(Faltante.Resultado, Faltante.FotoEnPreparacion), ReglasEjecucion.faltantes(form))
        assertEquals(
            "Falta: elegir el resultado y esperar que se prepare la foto.",
            ReglasEjecucion.textoFaltantes(ReglasEjecucion.faltantes(form)),
        )
    }

    // --- Estados de envío ---

    @Test
    fun `estado de envio de cada ejecucion guardada`() {
        assertEquals(EstadoEnvio.Guardado, EstadoEnvio.de(pending(QueueState.PENDING), reintentando = false))
        assertEquals(EstadoEnvio.Enviando, EstadoEnvio.de(pending(QueueState.PENDING), reintentando = true))
        assertEquals(EstadoEnvio.Error, EstadoEnvio.de(pending(QueueState.REJECTED), reintentando = false))
        assertEquals(EstadoEnvio.Error, EstadoEnvio.de(pending(QueueState.REJECTED), reintentando = true))
        assertEquals(EstadoEnvio.Confirmado, EstadoEnvio.de(pending(QueueState.SENT), reintentando = false))
        assertEquals("Guardado en el teléfono", EstadoEnvio.Guardado.etiqueta)
        assertEquals("No se pudo enviar", EstadoEnvio.Error.etiqueta)
    }

    @Test
    fun `estado de un vistazo`() {
        val listo = CuadrillaUi(loading = false, orders = listOf(order("a")))
        assertNull(Vistazo.de(listo))
        assertEquals(Vistazo.Cargando, Vistazo.de(CuadrillaUi(loading = true)))
        // Recargando con órdenes ya en pantalla no tapa las órdenes.
        assertNull(Vistazo.de(listo.copy(loading = true)))
        assertEquals(Vistazo.SinOrdenes, Vistazo.de(CuadrillaUi(loading = false)))
        assertEquals(Vistazo.Error, Vistazo.de(CuadrillaUi(loading = false, error = "Sin conexión")))
        assertEquals(Vistazo.EnvioPendiente, Vistazo.de(listo.copy(unsent = listOf(pending(QueueState.PENDING)))))
        assertEquals(
            Vistazo.EnvioConError,
            Vistazo.de(listo.copy(unsent = listOf(pending(QueueState.PENDING), pending(QueueState.REJECTED, "k2")))),
        )
        assertEquals(
            Vistazo.Reasignada,
            Vistazo.de(listo.copy(message = "La orden no existe.", ordenQuitada = true, unsent = listOf(pending(QueueState.PENDING)))),
        )
        // Un aviso común (por ejemplo, envío confirmado) no es reasignación.
        assertNull(Vistazo.de(listo.copy(message = "Ejecución confirmada por el servidor.")))
    }

    // --- Orden de las órdenes ---

    @Test
    fun `ordenes por prioridad, despues la mas antigua y por ultimo el id`() {
        val sorted = ordenarOrdenes(
            listOf(
                order("baja", "Baja", "2026-12-09T08:00:00Z"),
                order("media-tarde", "Media", "2026-12-09T12:00:00Z"),
                order("sin-prioridad", "Urgente?", "2026-12-09T07:00:00Z"),
                order("alta-sin-fecha", "Alta", null),
                order("media-temprano", "media", "2026-12-09T09:00:00Z"),
                order("alta-b", "ALTA", "2026-12-09T10:00:00Z"),
                order("alta-a", "Alta", "2026-12-09T10:00:00Z"),
            )
        )
        assertEquals(
            listOf("alta-a", "alta-b", "alta-sin-fecha", "media-temprano", "media-tarde", "baja", "sin-prioridad"),
            sorted.map { it.id },
        )
    }

    private fun order(id: String, prioridad: String = "Alta", fecha: String? = "2026-12-09T12:00:00Z") = OrdenCuadrilla(
        id = id,
        tipo = "Correctiva",
        estado = "Asignada",
        prioridad = prioridad,
        fechaAsignacion = fecha,
    )

    private fun pending(estado: String, key: String = "k1") = PendingExecution(
        idempotencyKey = key,
        idOrden = "o",
        ordenResumen = "Sumidero tapado",
        resultado = "Resuelto",
        observacion = null,
        lat = null,
        lon = null,
        fechaDispositivo = "2026-12-09T10:30:00-04:00",
        fotoPath = null,
        creadoEn = 0,
        estado = estado,
    )
}
