package com.visordatossig.operaciones.data.repository

import retrofit2.HttpException

/** Decides whether a queued field execution can never succeed and must leave the offline queue. */
object PendingExecutionPolicy {
    /** The API answers 404 when the task does not exist or belongs to another operator (audit fix S1). */
    fun shouldDiscard(error: Throwable): Boolean = error is HttpException && error.code() == 404
}
