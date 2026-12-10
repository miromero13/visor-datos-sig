package com.visordatossig.alerta.map

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import kotlin.math.cos
import kotlin.math.sin

/** Íconos dibujados en el teléfono para las capas propias (no dependen del sprite del servidor de mapas). */
internal object MapIcons {
    /** Círculo del acento con borde del fondo y una estrella: lugar guardado (S26). */
    fun favorite(density: Float, fill: Int, star: Int, border: Int): Bitmap {
        val size = (30 * density).toInt().coerceAtLeast(24)
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val c = size / 2f
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        paint.color = border
        canvas.drawCircle(c, c, c, paint)
        paint.color = fill
        canvas.drawCircle(c, c, c - 2.5f * density, paint)
        paint.color = star
        canvas.drawPath(starPath(c, c, c * 0.55f, c * 0.24f), paint)
        return bitmap
    }

    /** Flecha de navegación apuntando al norte (la capa la gira con el rumbo). */
    fun vehicle(density: Float, fill: Int, border: Int): Bitmap {
        val size = (44 * density).toInt().coerceAtLeast(32)
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val c = size / 2f
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        paint.color = border
        canvas.drawCircle(c, c, c, paint)
        paint.color = fill
        canvas.drawCircle(c, c, c - 3f * density, paint)
        paint.color = border
        val arrow = Path().apply {
            moveTo(c, size * 0.18f)
            lineTo(size * 0.74f, size * 0.76f)
            lineTo(c, size * 0.62f)
            lineTo(size * 0.26f, size * 0.76f)
            close()
        }
        canvas.drawPath(arrow, paint)
        return bitmap
    }

    private fun starPath(cx: Float, cy: Float, outer: Float, inner: Float): Path = Path().apply {
        for (i in 0 until 10) {
            val r = if (i % 2 == 0) outer else inner
            val a = Math.toRadians(-90.0 + i * 36.0)
            val x = cx + (r * cos(a)).toFloat()
            val y = cy + (r * sin(a)).toFloat()
            if (i == 0) moveTo(x, y) else lineTo(x, y)
        }
        close()
    }
}
