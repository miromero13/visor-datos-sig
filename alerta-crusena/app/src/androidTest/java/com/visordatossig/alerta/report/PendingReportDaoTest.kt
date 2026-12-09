package com.visordatossig.alerta.report

import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

/** Cola de reportes en Room (en memoria, en el dispositivo): las consultas que usa [ReportSender]. */
@RunWith(AndroidJUnit4::class)
class PendingReportDaoTest {

    private lateinit var db: AlertaDatabase
    private lateinit var dao: PendingReportDao

    @Before
    fun setUp() {
        db = Room.inMemoryDatabaseBuilder(InstrumentationRegistry.getInstrumentation().targetContext, AlertaDatabase::class.java).build()
        dao = db.pendingReports()
    }

    @After
    fun tearDown() = db.close()

    private fun report(key: String, creado: Long) =
        PendingReport(key, 1, "Calle anegada", -17.78, -63.18, "texto", "/data/foto-$key.jpg", creado)

    @Test
    fun pendingAreOldestFirstAndADuplicateKeyIsIgnored() = runBlocking {
        dao.insert(report("b", 2))
        dao.insert(report("a", 1))
        assertEquals(-1L, dao.insert(report("a", 9)))

        assertEquals(listOf("a", "b"), dao.pending().map { it.idempotencyKey })
    }

    @Test
    fun aConfirmedReportIsNeverOverwrittenNorDeleted() = runBlocking {
        dao.insert(report("a", 1))

        assertEquals(1, dao.markSent("a", "AC-1", "id-1", 100))
        assertEquals(0, dao.markSent("a", "AC-2", "id-2", 200))
        assertEquals(0, dao.markRetry("a", "error"))
        assertEquals(0, dao.markRejected("a", "error"))
        assertEquals(0, dao.deleteUnsent("a"))

        val row = dao.get("a")!!
        assertEquals(QueueState.SENT, row.estado)
        assertEquals("AC-1", row.codigoSeguimiento)
        assertNull(row.fotoPath)
        assertEquals(1, row.intentos)
        assertTrue(dao.pending().isEmpty())
        assertTrue(dao.observeUnsent().first().isEmpty())
    }

    @Test
    fun retryAndRejectionKeepTheReportVisibleUntilDiscarded() = runBlocking {
        dao.insert(report("a", 1))
        dao.insert(report("b", 2))

        dao.markRetry("a", "sin red")
        dao.markRejected("b", "dato inválido")

        assertEquals(listOf("a"), dao.pending().map { it.idempotencyKey })
        assertEquals(listOf("b", "a"), dao.observeUnsent().first().map { it.idempotencyKey })
        assertEquals("sin red", dao.get("a")!!.ultimoError)
        assertEquals(1, dao.deleteUnsent("b"))
        assertNull(dao.get("b"))
    }

    @Test
    fun oldConfirmationsArePruned() = runBlocking {
        dao.insert(report("a", 1))
        dao.insert(report("b", 2))
        dao.markSent("a", "AC-1", "id-1", 100)
        dao.markSent("b", "AC-2", "id-2", 500)

        assertEquals(1, dao.pruneSent(200))
        assertNull(dao.get("a"))
        assertEquals("AC-2", dao.get("b")!!.codigoSeguimiento)
    }
}
