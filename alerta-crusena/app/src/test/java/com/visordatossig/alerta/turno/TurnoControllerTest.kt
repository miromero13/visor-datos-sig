package com.visordatossig.alerta.turno

import com.visordatossig.alerta.session.ApiSession
import com.visordatossig.alerta.testing.MemorySessionStore
import com.visordatossig.alerta.testing.MemoryStorage
import com.visordatossig.alerta.testing.cuenta
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Duration
import java.time.Instant

/** S29 · D1 · C7: turno de cuadrilla con la posición cada 15 s, sin conexión, 401/403, fin y pérdida del rol. */
@OptIn(ExperimentalCoroutinesApi::class)
class TurnoControllerTest {

    private val storage = MemoryStorage()
    private val session = MemorySessionStore(sesion("Cuadrilla", "Ciudadano"))
    private val servicio = FakeTurnoServicio()
    private var finProgramado = 0
    private var enCola = 2

    private fun sesion(vararg roles: String) = ApiSession("acc-1", "ref-1", "2099-01-01T00:00:00+00:00", cuenta(*roles))

    private fun TestScope.controller(sender: PosicionSender): TurnoController = TurnoController(
        store = TurnoStore(storage),
        session = session,
        sender = sender,
        enCola = { enCola },
        servicio = servicio,
        fin = FinScheduler { finProgramado++ },
        clock = VirtualClock(testScheduler),
    )

    private fun TestScope.punto(lat: Double, segundosAtras: Long = 0) = PuntoTurno(
        lat = lat,
        lon = -63.18,
        precisionM = 8.5,
        rumboGrados = 90.0,
        velocidadMs = 4.2,
        tomadoEn = VirtualClock(testScheduler).instant().minusSeconds(segundosAtras),
    )

    @Test
    fun startingAShiftPersistsItAndStartsTheForegroundServiceAndSurvivesProcessDeath() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        assertFalse(turno.estado.value.activo)

        assertTrue(turno.iniciar())

        assertTrue(turno.estado.value.activo)
        assertEquals(Instant.parse("2026-12-10T14:30:00Z"), turno.estado.value.desde)
        assertEquals(1, servicio.iniciadas)

        // El proceso muere: un controlador nuevo con las mismas preferencias sigue en turno y vuelve a mostrar el aviso.
        val revivido = controller(sender)
        assertTrue(revivido.estado.value.activo)
        revivido.restaurar()
        assertEquals(2, servicio.iniciadas)
    }

    @Test
    fun anAccountWithoutTheCuadrillaRoleCannotStartAShift() = runTest {
        session.save(sesion("Ciudadano"))
        val turno = controller(FakePosicionSender(VirtualClock(testScheduler)))

        assertFalse(turno.iniciar())

        assertFalse(turno.estado.value.activo)
        assertEquals(TurnoMensajes.SIN_ROL_INICIO, turno.estado.value.mensaje)
        assertEquals(0, servicio.iniciadas)
        assertNull(TurnoStore(storage).leer())
    }

    @Test
    fun postsTheLatestPositionEvery15SecondsWithTheContractBody() = runTest {
        val clock = VirtualClock(testScheduler)
        val sender = FakePosicionSender(clock)
        val turno = controller(sender)
        val puntos = MutableStateFlow<PuntoTurno?>(punto(-17.78))
        turno.iniciar()

        val job = launch { turno.correr(puntos.filterNotNull()) }
        runCurrent()
        advanceTimeBy(10_000); runCurrent()
        puntos.value = punto(-17.79)
        advanceTimeBy(5_000); runCurrent() // t = 15 s
        advanceTimeBy(15_000); runCurrent() // t = 30 s: sin punto nuevo, no se envía
        advanceTimeBy(10_000); runCurrent()
        puntos.value = punto(-17.80)
        advanceTimeBy(5_000); runCurrent() // t = 45 s
        job.cancel()

        assertEquals(listOf(0L, 15L, 45L), sender.envios.map { Duration.between(Instant.parse("2026-12-10T14:30:00Z"), it.en).seconds })
        assertEquals(listOf(-17.78, -17.79, -17.80), sender.envios.map { it.body.lat })
        val primero = sender.envios.first().body
        assertEquals(-63.18, primero.lon, 0.0)
        assertEquals(8.5, primero.precisionM!!, 0.0)
        assertEquals(90.0, primero.rumboGrados!!, 0.0)
        assertEquals(4.2, primero.velocidadMs!!, 0.0)
        assertEquals("2026-12-10T10:30:00-04:00", primero.fechaDispositivo)
        assertEquals(2, primero.ejecucionesEnCola)
        assertEquals("activo", primero.turno)
        assertEquals("2026-12-10T10:30:10-04:00", sender.envios[1].body.fechaDispositivo)
        assertEquals(Instant.parse("2026-12-10T14:30:45Z"), turno.estado.value.ultimoEnvio)
        assertFalse(turno.estado.value.sinConexion)
    }

    @Test
    fun offlineKeepsOnlyTheLatestPointAndSendsItWhenTheNetworkComesBack() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        sender.responder(EnvioPosicion.Reintentar("sin red"), EnvioPosicion.Reintentar("sin red"), EnvioPosicion.Ok)
        val turno = controller(sender)
        val puntos = MutableStateFlow<PuntoTurno?>(punto(-17.70))
        turno.iniciar()

        val job = launch { turno.correr(puntos.filterNotNull()) }
        runCurrent() // t = 0: falla
        assertTrue(turno.estado.value.sinConexion)
        puntos.value = punto(-17.71)
        puntos.value = punto(-17.72) // dos puntos entre envíos: solo cuenta el último
        advanceTimeBy(15_000); runCurrent() // t = 15: falla
        puntos.value = punto(-17.73)
        advanceTimeBy(15_000); runCurrent() // t = 30: vuelve la red
        advanceTimeBy(30_000); runCurrent() // nada nuevo: no se reenvía
        job.cancel()

        assertEquals(listOf(-17.70, -17.72, -17.73), sender.envios.map { it.body.lat })
        assertFalse(turno.estado.value.sinConexion)
        assertTrue(turno.estado.value.activo)
    }

    @Test
    fun aStalePointIsDroppedInsteadOfSentWhenTheNetworkComesBack() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        sender.responder(EnvioPosicion.Reintentar("sin red"))
        val turno = controller(sender)
        val puntos = MutableStateFlow<PuntoTurno?>(punto(-17.70))
        turno.iniciar()

        val job = launch { turno.correr(puntos.filterNotNull()) }
        runCurrent()
        advanceTimeBy(120_000); runCurrent() // t = 120 s: el punto tiene 2 min, último intento
        val intentos = sender.envios.size
        sender.siempre(EnvioPosicion.Ok)
        advanceTimeBy(60_000); runCurrent() // vuelve la red con un punto viejo: no se manda
        job.cancel()

        assertEquals(9, intentos) // t = 0, 15, …, 120
        assertEquals(intentos, sender.envios.size)
        assertTrue(turno.estado.value.esperandoUbicacion)
        assertTrue(turno.estado.value.activo)
    }

    @Test
    fun unauthorizedStopsTheShiftAndShowsTheSessionMessage() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        sender.responder(EnvioPosicion.SesionVencida)
        val turno = controller(sender)
        turno.iniciar()

        val job = launch { turno.correr(MutableStateFlow(punto(-17.7))) }
        runCurrent()
        advanceTimeBy(60_000); runCurrent()

        assertTrue(job.isCompleted)
        assertEquals(1, sender.envios.size)
        assertFalse(turno.estado.value.activo)
        assertTrue(turno.estado.value.sesionVencida)
        assertEquals(TurnoMensajes.SESION_VENCIDA, turno.estado.value.mensaje)
        assertEquals(1, servicio.detenidas)
        assertNull(TurnoStore(storage).leer())
    }

    @Test
    fun forbiddenStopsTheShift() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        sender.responder(EnvioPosicion.SinRol)
        val turno = controller(sender)
        turno.iniciar()

        val job = launch { turno.correr(MutableStateFlow(punto(-17.7))) }
        runCurrent()

        assertTrue(job.isCompleted)
        assertFalse(turno.estado.value.activo)
        assertFalse(turno.estado.value.sesionVencida)
        assertEquals(TurnoMensajes.SIN_ROL, turno.estado.value.mensaje)
        assertEquals(1, servicio.detenidas)
        assertNull(TurnoStore(storage).leer())
    }

    @Test
    fun anInvalidPointIsDroppedAndTheShiftContinues() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        sender.responder(EnvioPosicion.Invalido("Coordenadas inválidas"), EnvioPosicion.Ok)
        val turno = controller(sender)
        turno.iniciar()

        val job = launch { turno.correr(MutableStateFlow(punto(-17.7))) }
        runCurrent()
        advanceTimeBy(30_000); runCurrent()
        job.cancel()

        assertEquals(1, sender.envios.size)
        assertTrue(turno.estado.value.activo)
    }

    @Test
    fun endingTheShiftPostsFinWithTheLastPositionAndStops() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val job = launch { turno.correr(MutableStateFlow(punto(-17.75))) }
        runCurrent()
        advanceTimeBy(20_000); runCurrent()
        enCola = 0

        turno.terminar()
        runCurrent()

        val fin = sender.envios.last().body
        assertEquals("fin", fin.turno)
        assertEquals(-17.75, fin.lat, 0.0)
        assertEquals("2026-12-10T10:30:20-04:00", fin.fechaDispositivo)
        assertEquals(0, fin.ejecucionesEnCola)
        assertFalse(turno.estado.value.activo)
        assertEquals(TurnoMensajes.TERMINADO, turno.estado.value.mensaje)
        assertEquals(1, servicio.detenidas)
        assertNull(TurnoStore(storage).leer())
        assertTrue(job.isCompleted)
        assertEquals(0, finProgramado)
    }

    @Test
    fun finAfterProcessDeathUsesThePersistedLastPosition() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val antes = controller(sender)
        antes.iniciar()
        val job = launch { antes.correr(MutableStateFlow(punto(-17.76))) }
        runCurrent()
        job.cancel()

        val despues = controller(sender)
        despues.terminar()

        assertEquals(listOf("activo", "fin"), sender.envios.map { it.body.turno })
        assertEquals(-17.76, sender.envios.last().body.lat, 0.0)
    }

    @Test
    fun finWithoutNetworkIsKeptAndRetriedInTheBackground() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val job = launch { turno.correr(MutableStateFlow(punto(-17.75))) }
        runCurrent()
        sender.siempre(EnvioPosicion.Reintentar("sin red"))

        turno.terminar()

        assertEquals(1, finProgramado)
        assertNotNull(TurnoStore(storage).finPendiente())
        assertFalse(turno.estado.value.activo)
        job.cancel()

        assertFalse(turno.enviarFinPendiente()) // sigue sin red: reintentar
        sender.siempre(EnvioPosicion.Ok)
        assertTrue(turno.enviarFinPendiente())
        assertNull(TurnoStore(storage).finPendiente())
        assertEquals(listOf("activo", "fin", "fin", "fin"), sender.envios.map { it.body.turno })
    }

    @Test
    fun anOldPendingFinIsDiscarded() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val job = launch { turno.correr(MutableStateFlow(punto(-17.75))) }
        runCurrent()
        sender.siempre(EnvioPosicion.Reintentar("sin red"))
        turno.terminar()
        job.cancel()
        val enviosAntes = sender.envios.size

        advanceTimeBy(Duration.ofHours(13).toMillis())

        assertTrue(turno.enviarFinPendiente())
        assertEquals(enviosAntes, sender.envios.size)
        assertNull(TurnoStore(storage).finPendiente())
    }

    @Test
    fun losingTheCuadrillaRoleEndsTheShift() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val observador = launch { turno.observarSesion() }
        runCurrent()

        session.save(sesion("Ciudadano"))
        runCurrent()

        assertFalse(turno.estado.value.activo)
        assertEquals(TurnoMensajes.SIN_ROL, turno.estado.value.mensaje)
        assertEquals(1, servicio.detenidas)
        assertNull(TurnoStore(storage).leer())
        observador.cancel()
    }

    @Test
    fun clearingTheSessionEndsTheShift() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val observador = launch { turno.observarSesion() }
        runCurrent()

        session.clear() // cierre de sesión, cuenta eliminada o sesión rechazada por la API
        runCurrent()

        assertFalse(turno.estado.value.activo)
        assertEquals(TurnoMensajes.SESION_CERRADA, turno.estado.value.mensaje)
        assertEquals(1, servicio.detenidas)
        assertNull(TurnoStore(storage).leer())
        observador.cancel()
    }

    @Test
    fun aShiftSavedForAnotherAccountIsNotRestored() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        controller(sender).iniciar()
        session.save(ApiSession("acc-2", "ref-2", null, cuenta("Cuadrilla").copy(id = "otra-cuenta")))

        val turno = controller(sender)
        turno.restaurar()

        assertFalse(turno.estado.value.activo)
        assertEquals(1, servicio.iniciadas)
        assertNull(TurnoStore(storage).leer())
    }

    @Test
    fun logoutHookEndsTheShiftWhileTheSessionIsStillValid() = runTest {
        val sender = FakePosicionSender(VirtualClock(testScheduler))
        val turno = controller(sender)
        turno.iniciar()
        val job = launch { turno.correr(MutableStateFlow(punto(-17.75))) }
        runCurrent()

        turno.alCerrarSesion()

        assertEquals("fin", sender.envios.last().body.turno)
        assertFalse(turno.estado.value.activo)
        assertEquals(TurnoMensajes.SESION_CERRADA, turno.estado.value.mensaje)
        job.cancel()
    }
}
