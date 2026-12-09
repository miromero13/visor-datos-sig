package com.visordatossig.alerta.cuadrilla

import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.visordatossig.alerta.report.AlertaDatabase
import com.visordatossig.alerta.report.QueueState
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

/** Cola de ejecuciones de cuadrilla en Room (en memoria, en el dispositivo): las consultas que usa [ExecutionSender]. */
@RunWith(AndroidJUnit4::class)
class PendingExecutionDaoTest {

    private lateinit var db: AlertaDatabase
    private lateinit var dao: PendingExecutionDao

    @Before
    fun setUp() {
        db = Room.inMemoryDatabaseBuilder(InstrumentationRegistry.getInstrumentation().targetContext, AlertaDatabase::class.java).build()
        dao = db.pendingExecutions()
    }

    @After
    fun tearDown() = db.close()

    private fun execution(key: String, creado: Long, idOrden: String = "ord-1") = PendingExecution(
        idempotencyKey = key,
        idOrden = idOrden,
        ordenResumen = "Sumidero tapado · AC-1",
        resultado = ExecutionResult.Resuelto.apiValue,
        observacion = "Limpio",
        lat = -17.78,
        lon = -63.18,
        fechaDispositivo = "2026-12-09T10:30:00-04:00",
        fotoPath = "/data/ej-$key.jpg",
        creadoEn = creado,
    )

    @Test
    fun pendingAreOldestFirstAndADuplicateKeyIsIgnored() = runBlocking {
        dao.insert(execution("b", 2))
        dao.insert(execution("a", 1))
        assertEquals(-1L, dao.insert(execution("a", 9)))

        assertEquals(listOf("a", "b"), dao.pending().map { it.idempotencyKey })
    }

    @Test
    fun aConfirmedExecutionIsNeverOverwrittenNorDeleted() = runBlocking {
        dao.insert(execution("a", 1))

        assertEquals(1, dao.markSent("a", "ej-1", 100))
        assertEquals(0, dao.markSent("a", "ej-2", 200))
        assertEquals(0, dao.markRetry("a", "error"))
        assertEquals(0, dao.markRejected("a", "error"))
        assertEquals(0, dao.deleteUnsent("a"))

        val row = dao.get("a")!!
        assertEquals(QueueState.SENT, row.estado)
        assertEquals("ej-1", row.idEjecucion)
        assertNull(row.fotoPath)
        assertEquals(1, row.intentos)
        assertTrue(dao.pending().isEmpty())
        assertTrue(dao.observeUnsent().first().isEmpty())
    }

    @Test
    fun retryAndRejectionKeepTheExecutionVisibleUntilDiscarded() = runBlocking {
        dao.insert(execution("a", 1))
        dao.insert(execution("b", 2))

        dao.markRetry("a", "sin red")
        dao.markRejected("b", "La orden no existe.")

        assertEquals(listOf("a"), dao.pending().map { it.idempotencyKey })
        assertEquals(listOf("b", "a"), dao.observeUnsent().first().map { it.idempotencyKey })
        assertEquals("sin red", dao.get("a")!!.ultimoError)
        assertEquals(1, dao.deleteUnsent("b"))
        assertNull(dao.get("b"))
    }
}
