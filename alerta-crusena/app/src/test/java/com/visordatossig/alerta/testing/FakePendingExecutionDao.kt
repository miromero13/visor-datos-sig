package com.visordatossig.alerta.testing

import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.cuadrilla.PendingExecutionDao
import com.visordatossig.alerta.report.QueueState
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.map

/** Doble en memoria de [PendingExecutionDao] con las mismas reglas que el SQL de Room. */
class FakePendingExecutionDao : PendingExecutionDao {

    private val rows = MutableStateFlow<Map<String, PendingExecution>>(emptyMap())

    override suspend fun insert(execution: PendingExecution): Long {
        if (execution.idempotencyKey in rows.value) return -1L
        rows.value = rows.value + (execution.idempotencyKey to execution)
        return 1L
    }

    override suspend fun get(key: String): PendingExecution? = rows.value[key]

    override suspend fun pending(): List<PendingExecution> =
        rows.value.values.filter { it.estado == QueueState.PENDING }.sortedBy { it.creadoEn }

    override fun observeUnsent(): Flow<List<PendingExecution>> =
        rows.map { map -> map.values.filter { it.estado != QueueState.SENT }.sortedByDescending { it.creadoEn } }

    override fun observeForOrder(idOrden: String): Flow<List<PendingExecution>> =
        rows.map { map -> map.values.filter { it.idOrden == idOrden && it.estado != QueueState.SENT }.sortedByDescending { it.creadoEn } }

    override suspend fun markSent(key: String, idEjecucion: String, enviadoEn: Long): Int = updatePending(key) {
        it.copy(
            estado = QueueState.SENT,
            idEjecucion = idEjecucion,
            enviadoEn = enviadoEn,
            fotoPath = null,
            ultimoError = null,
            intentos = it.intentos + 1,
        )
    }

    override suspend fun markRetry(key: String, error: String): Int = updatePending(key) {
        it.copy(intentos = it.intentos + 1, ultimoError = error)
    }

    override suspend fun markRejected(key: String, error: String): Int = updatePending(key) {
        it.copy(estado = QueueState.REJECTED, intentos = it.intentos + 1, ultimoError = error)
    }

    override suspend fun deleteUnsent(key: String): Int {
        val row = rows.value[key] ?: return 0
        if (row.estado == QueueState.SENT) return 0
        rows.value = rows.value - key
        return 1
    }

    override suspend fun pruneSent(before: Long): Int {
        val keep = rows.value.filterValues { !(it.estado == QueueState.SENT && (it.enviadoEn ?: Long.MAX_VALUE) < before) }
        val removed = rows.value.size - keep.size
        rows.value = keep
        return removed
    }

    private fun updatePending(key: String, change: (PendingExecution) -> PendingExecution): Int {
        val row = rows.value[key] ?: return 0
        if (row.estado != QueueState.PENDING) return 0
        rows.value = rows.value + (key to change(row))
        return 1
    }
}
