package com.visordatossig.alerta.report

import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.RoomDatabase
import androidx.room.migration.Migration
import androidx.sqlite.db.SupportSQLiteDatabase
import com.visordatossig.alerta.cuadrilla.PendingExecution
import com.visordatossig.alerta.cuadrilla.PendingExecutionDao
import kotlinx.coroutines.flow.Flow

/** Estados de un reporte en la cola local (no son estados del incidente en la API). */
object QueueState {
    /** Guardado en el teléfono, todavía sin confirmar por la API. */
    const val PENDING = "PendienteEnvio"
    /** La API lo recibió (201): tiene código de seguimiento y nunca se reenvía. */
    const val SENT = "Enviado"
    /** La API lo rechazó por un dato inválido (400/403): no se reintenta solo. */
    const val REJECTED = "Rechazado"
}

/**
 * Un reporte guardado en el teléfono. [idempotencyKey] (UUID) identifica el reporte en todos los intentos y viaja
 * en `Idempotency-Key`; una fila [QueueState.SENT] es la prueba local de que ya se envió.
 */
@Entity(tableName = "reportes_pendientes")
data class PendingReport(
    @PrimaryKey val idempotencyKey: String,
    val idTipo: Int,
    val tipoNombre: String,
    val lat: Double,
    val lon: Double,
    val descripcion: String?,
    /** Foto ya achicada y sin EXIF, en el almacenamiento privado de la app; se borra al confirmarse el envío. */
    val fotoPath: String?,
    val creadoEn: Long,
    val estado: String = QueueState.PENDING,
    val intentos: Int = 0,
    val ultimoError: String? = null,
    val codigoSeguimiento: String? = null,
    val idIncidente: String? = null,
    val enviadoEn: Long? = null,
)

@Dao
interface PendingReportDao {
    @Insert(onConflict = OnConflictStrategy.IGNORE)
    suspend fun insert(report: PendingReport): Long

    @Query("SELECT * FROM reportes_pendientes WHERE idempotencyKey = :key")
    suspend fun get(key: String): PendingReport?

    @Query("SELECT * FROM reportes_pendientes WHERE estado = 'PendienteEnvio' ORDER BY creadoEn")
    suspend fun pending(): List<PendingReport>

    /** Lo que todavía no tiene código: pendientes de envío y rechazados. */
    @Query("SELECT * FROM reportes_pendientes WHERE estado != 'Enviado' ORDER BY creadoEn DESC")
    fun observeUnsent(): Flow<List<PendingReport>>

    /** Solo cambia una fila que sigue pendiente: una confirmación nunca se pisa. */
    @Query(
        "UPDATE reportes_pendientes SET estado = 'Enviado', codigoSeguimiento = :codigo, idIncidente = :idIncidente, " +
            "enviadoEn = :enviadoEn, fotoPath = NULL, ultimoError = NULL, intentos = intentos + 1 " +
            "WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'"
    )
    suspend fun markSent(key: String, codigo: String, idIncidente: String, enviadoEn: Long): Int

    @Query("UPDATE reportes_pendientes SET intentos = intentos + 1, ultimoError = :error WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'")
    suspend fun markRetry(key: String, error: String): Int

    @Query("UPDATE reportes_pendientes SET estado = 'Rechazado', intentos = intentos + 1, ultimoError = :error WHERE idempotencyKey = :key AND estado = 'PendienteEnvio'")
    suspend fun markRejected(key: String, error: String): Int

    @Query("DELETE FROM reportes_pendientes WHERE idempotencyKey = :key AND estado != 'Enviado'")
    suspend fun deleteUnsent(key: String): Int

    /** Las confirmaciones viejas ya figuran en «Mis reportes» de la API. */
    @Query("DELETE FROM reportes_pendientes WHERE estado = 'Enviado' AND enviadoEn < :before")
    suspend fun pruneSent(before: Long): Int
}

@Database(entities = [PendingReport::class, PendingExecution::class], version = 2, exportSchema = false)
abstract class AlertaDatabase : RoomDatabase() {
    abstract fun pendingReports(): PendingReportDao
    abstract fun pendingExecutions(): PendingExecutionDao

    companion object {
        const val NAME = "alerta-crucena.db"

        val MIGRATION_1_2 = object : Migration(1, 2) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `ejecuciones_pendientes` (
                        `idempotencyKey` TEXT NOT NULL,
                        `idOrden` TEXT NOT NULL,
                        `ordenResumen` TEXT NOT NULL,
                        `resultado` TEXT NOT NULL,
                        `observacion` TEXT,
                        `lat` REAL,
                        `lon` REAL,
                        `fechaDispositivo` TEXT NOT NULL,
                        `fotoPath` TEXT,
                        `creadoEn` INTEGER NOT NULL,
                        `estado` TEXT NOT NULL,
                        `intentos` INTEGER NOT NULL,
                        `ultimoError` TEXT,
                        `idEjecucion` TEXT,
                        `enviadoEn` INTEGER,
                        PRIMARY KEY(`idempotencyKey`)
                    )
                    """.trimIndent()
                )
            }
        }
    }
}
