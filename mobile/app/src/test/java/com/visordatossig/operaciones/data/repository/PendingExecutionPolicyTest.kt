package com.visordatossig.operaciones.data.repository

import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import retrofit2.HttpException
import retrofit2.Response
import java.io.IOException

class PendingExecutionPolicyTest {
    private fun http(code: Int) = HttpException(Response.error<Any>(code, "".toResponseBody(null)))

    @Test
    fun `a task the server reports as missing or not owned is dropped from the queue`() {
        assertTrue(PendingExecutionPolicy.shouldDiscard(http(404)))
    }

    @Test
    fun `network, auth and server errors keep the execution queued`() {
        assertFalse(PendingExecutionPolicy.shouldDiscard(IOException("offline")))
        assertFalse(PendingExecutionPolicy.shouldDiscard(http(401)))
        assertFalse(PendingExecutionPolicy.shouldDiscard(http(500)))
        assertFalse(PendingExecutionPolicy.shouldDiscard(http(503)))
    }
}
