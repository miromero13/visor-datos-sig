package com.visordatossig.alerta.testing

import com.visordatossig.alerta.report.PendingReport
import com.visordatossig.alerta.report.PendingReportDao
import com.visordatossig.alerta.report.QueueState
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.map

/**
 * Solo pruebas: la misma semántica que las consultas de [PendingReportDao] (Room), en memoria. Las consultas reales
 * se prueban contra Room en el dispositivo (androidTest `PendingReportDaoTest`).
 */
class FakePendingReportDao : PendingReportDao {
    val rows = MutableStateFlow<Map<String, PendingReport>>(emptyMap())

    fun all(): List<PendingReport> = rows.value.values.sortedBy { it.creadoEn }

    private fun update(key: String, condition: (PendingReport) -> Boolean, change: (PendingReport) -> PendingReport): Int {
        val current = rows.value[key]?.takeIf(condition) ?: return 0
        rows.value = rows.value + (key to change(current))
        return 1
    }

    override suspend fun insert(report: PendingReport): Long {
        if (rows.value.containsKey(report.idempotencyKey)) return -1
        rows.value = rows.value + (report.idempotencyKey to report)
        return rows.value.size.toLong()
    }

    override suspend fun get(key: String): PendingReport? = rows.value[key]

    override suspend fun pending(): List<PendingReport> = all().filter { it.estado == QueueState.PENDING }

    override fun observeUnsent(): Flow<List<PendingReport>> =
        rows.map { m -> m.values.filter { it.estado != QueueState.SENT }.sortedByDescending { it.creadoEn } }

    override suspend fun markSent(key: String, codigo: String, idIncidente: String, enviadoEn: Long): Int =
        update(key, { it.estado == QueueState.PENDING }) {
            it.copy(estado = QueueState.SENT, codigoSeguimiento = codigo, idIncidente = idIncidente, enviadoEn = enviadoEn, fotoPath = null, ultimoError = null, intentos = it.intentos + 1)
        }

    override suspend fun markRetry(key: String, error: String): Int =
        update(key, { it.estado == QueueState.PENDING }) { it.copy(intentos = it.intentos + 1, ultimoError = error) }

    override suspend fun markRejected(key: String, error: String): Int =
        update(key, { it.estado == QueueState.PENDING }) { it.copy(estado = QueueState.REJECTED, intentos = it.intentos + 1, ultimoError = error) }

    override suspend fun deleteUnsent(key: String): Int {
        val row = rows.value[key]?.takeIf { it.estado != QueueState.SENT } ?: return 0
        rows.value = rows.value - row.idempotencyKey
        return 1
    }

    override suspend fun pruneSent(before: Long): Int {
        val old = rows.value.values.filter { it.estado == QueueState.SENT && (it.enviadoEn ?: Long.MAX_VALUE) < before }
        rows.value = rows.value - old.map { it.idempotencyKey }.toSet()
        return old.size
    }
}
