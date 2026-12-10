package com.visordatossig.alerta.ui.cuadrilla

import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.cuenta
import com.visordatossig.alerta.turno.EnvioPosicion
import com.visordatossig.alerta.turno.FakePosicionSender
import com.visordatossig.alerta.turno.FakeTurnoServicio
import com.visordatossig.alerta.turno.FinScheduler
import com.visordatossig.alerta.turno.PuntoTurno
import com.visordatossig.alerta.turno.TurnoController
import com.visordatossig.alerta.turno.TurnoEstado
import com.visordatossig.alerta.turno.TurnoMensajes
import com.visordatossig.alerta.turno.TurnoStore
import com.visordatossig.alerta.turno.TurnoTextos
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import java.time.Clock
import java.time.Instant
import java.time.ZoneOffset

/** S29 · D1: «Iniciar turno» / «Terminar turno» con la explicación previa y los permisos (Turno y Manos libres). */
class TurnoViewModelTest {

    @get:Rule
    val main = MainDispatcherRule()

    private val clock = Clock.fixed(Instant.parse("2026-12-10T14:30:00Z"), ZoneOffset.ofHours(-4))
    private val storage = MemoryStorage()
    private val session = MemorySessionStore(ApiSession("acc-1", "ref-1", null, cuenta("Cuadrilla")))
    private val servicio = FakeTurnoServicio()
    private val sender = FakePosicionSender(clock)

    private fun controller() = TurnoController(TurnoStore(storage), session, sender, { 0 }, servicio, FinScheduler { }, clock)

    @Test
    fun startingShowsTheRationaleFirstAndStartsOnlyWithPreciseLocation() {
        val vm = TurnoViewModel(controller())
        assertFalse(vm.ui.value.estado.activo)
        assertFalse(vm.ui.value.explicacion)

        vm.pedirInicio()
        assertTrue(vm.ui.value.explicacion)
        assertEquals(0, servicio.iniciadas)

        vm.permisosResueltos(ubicacionPrecisa = false)
        assertFalse(vm.ui.value.explicacion)
        assertFalse(vm.ui.value.estado.activo)
        assertEquals(TurnoMensajes.SIN_PERMISO, vm.ui.value.mensaje)
        assertEquals(0, servicio.iniciadas)

        vm.pedirInicio()
        assertNull(vm.ui.value.mensaje)
        vm.permisosResueltos(ubicacionPrecisa = true)
        assertTrue(vm.ui.value.estado.activo)
        assertEquals(1, servicio.iniciadas)
    }

    @Test
    fun cancellingTheRationaleDoesNotStart() {
        val vm = TurnoViewModel(controller())
        vm.pedirInicio()

        vm.cancelarExplicacion()

        assertFalse(vm.ui.value.explicacion)
        assertFalse(vm.ui.value.estado.activo)
        assertEquals(0, servicio.iniciadas)
    }

    @Test
    fun endingTheShiftStopsItAndShowsTheMessage() {
        val turno = controller()
        turno.iniciar()
        val vm = TurnoViewModel(turno)
        assertTrue(vm.ui.value.estado.activo)

        vm.terminar()

        assertFalse(vm.ui.value.estado.activo)
        assertEquals(TurnoMensajes.TERMINADO, vm.ui.value.mensaje)
        assertEquals(1, servicio.detenidas)
        vm.cerrarMensaje()
        assertNull(vm.ui.value.mensaje)
    }

    @Test
    fun theShiftStateSurvivesANewScreenAndProcess() {
        controller().iniciar()

        val vm = TurnoViewModel(controller())

        assertTrue(vm.ui.value.estado.activo)
    }

    @Test
    fun statusTextsInVoseo() {
        val zona = ZoneOffset.ofHours(-4)
        assertEquals("Turno sin iniciar", TurnoTextos.titulo(TurnoEstado()))
        assertEquals("Iniciá el turno para que la Sala vea dónde está tu cuadrilla.", TurnoTextos.detalle(TurnoEstado(), zona))
        val activo = TurnoEstado(activo = true, desde = clock.instant())
        assertEquals("Turno activo · compartiendo ubicación", TurnoTextos.titulo(activo))
        assertEquals("Buscando tu ubicación…", TurnoTextos.detalle(activo.copy(esperandoUbicacion = true), zona))
        assertEquals(
            "Sin conexión: enviamos tu última posición al volver la señal.",
            TurnoTextos.detalle(activo.copy(sinConexion = true, ultimoEnvio = clock.instant()), zona),
        )
        assertEquals(
            "Última posición enviada a las 10:30.",
            TurnoTextos.detalle(activo.copy(ultimoEnvio = clock.instant()), zona),
        )
    }

    @Test
    fun anUnauthorizedPositionShowsTheSessionMessage() {
        sender.responder(EnvioPosicion.SesionVencida)
        val turno = controller()
        val vm = TurnoViewModel(turno)
        vm.pedirInicio()
        vm.permisosResueltos(ubicacionPrecisa = true)

        turno.alRecibirPunto(PuntoTurno(-17.7, -63.1, null, null, null, clock.instant()))
        runBlocking { turno.enviarUltimo() }

        assertFalse(vm.ui.value.estado.activo)
        assertEquals(TurnoMensajes.SESION_VENCIDA, vm.ui.value.mensaje)
    }
}
