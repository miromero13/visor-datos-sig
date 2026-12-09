package com.visordatossig.alerta.cuadrilla

import androidx.room.Dao
import androidx.room.Entity
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import com.visordatossig.alerta.report.QueueState
import kotlinx.coroutines.flow.Flow

/** Resultados válidos de una ejecución de cuadrilla (Etapa 7; coinciden con `ResultadosEjecucion` en la API). */
enum class ExecutionResult(val apiValue: String, val label: String, val subtitle: String) {
    Resuelto("Resuelto", "Resuelto", "Problema solucionado; resuelve el incidente y levanta la restricción."),
    NoResuelto("NoResuelto", "No resuelto", "No se pudo resolver ahora; la orden sigue abierta."),
    Observado("Observado", "Observado", "Queda una observación para seguimiento; la orden sigue abierta."),
}

/**
 * Una ejecución de cuadrilla guardada en el teléfono. [idempotencyKey] (UUID) se genera una sola vez al crearla y
 * viaja en `Idempotency-Key` en cada reintento; [fechaDispositivo] (ISO 8601 con zona horaria) también se fija una vez
 * para que el hash del servidor reconozca los reintentos aunque cambie el envío multipart.
 */
@Entity(tableName = "ejecuciones_pendientes")
data class PendingExecution(
    @PrimaryKey val idempotencyKey: String,
    val idOrden: String,
    val ordenResumen: String,
    val resultado: String,
    val observacion: String?,
    val lat: Double?,
    val lon: Double?,
    val fechaDispositivo: String,
    /** Foto ya achicada y sin EXIF en almacenamiento privado; se borra al confirmarse el envío. */
    val fotoPath: String?,
    val creadoEn: Long,
    val estado: String = QueueState.PENDING,
    val intentos: Int = 0,
    val ultimoError: String? = null,
    val idEjecucion: String? = null,
    val enviadoEn: Long? = null,
)

@Dao
interface PendingExecutionDao {
    @Insert(onConflict = OnConflictStrategy.IGNORE)
    suspend fun insert(execution: PendingExecution): Long

    @Query("SELECT * FROM ejecuciones_pendientes WHERE idempotencyKey = :key")
    suspend fun get(key: String): PendingExecution?

    @Query("SELECT * FROM ejecuciones_pendientes WHERE estado = 'PendienteEnvio' ORDER BY creadoEn")
    suspend fun pending(): List<PendingExecution>

    @Query("SELECT * FROM ejecuciones_pendientes WHERE estado != 'Enviado' ORDER BY creadoEn DESC")
    fun observeUnsent(): Flow<List<PendingExecution>>

    @Query("SELECT * FROM ejecuciones_pendientes WHERE idOrden = :idOrden AND estado != 'Enviado' ORDER BY creadoEn DESC")
    fun observeForOrder(idOrden: String): Flow<List<PendingExecution>>

    /** Solo cambia una fila que sigue pendiente: una ejecución confirmada nunca se pisa ni se reenvía. */
    @Query(
        "UPDATE ejecuciones_pendientes SET estado = 'Enviado', idEjecucion = :idEjecucion, " +
            "enviadoEn = :enviadoEn, fotoPath = NULL, ultimoError = NULL, intentos = intentos + 1 " +
            "WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'"
    )
    suspend fun markSent(key: String, idEjecucion: String, enviadoEn: Long): Int

    @Query("UPDATE ejecuciones_pendientes SET intentos = intentos + 1, ultimoError = :error WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'")
    suspend fun markRetry(key: String, error: String): Int

    @Query("UPDATE ejecuciones_pendientes SET estado = 'Rechazado', intentos = intentos + 1, ultimoError = :error WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'")
    suspend fun markRejected(key: String, error: String): Int

    @Query("DELETE FROM ejecuciones_pendientes WHERE idempotencyKey = :key AND estado != 'Enviado'")
    suspend fun deleteUnsent(key: String): Int

    @Query("DELETE FROM ejecuciones_pendientes WHERE estado = 'Enviado' AND enviadoEn < :before")
    suspend fun pruneSent(before: Long): Int
}
