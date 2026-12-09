package com.visordatossig.alerta.report

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import androidx.exifinterface.media.ExifInterface
import java.io.File
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Foto del reporte: se achica y se recomprime en el teléfono antes de guardarla en la cola. El JPEG nuevo no lleva
 * EXIF (ni GPS): la orientación se aplica a los píxeles. La API igual vuelve a quitar los metadatos (S2).
 */
object PhotoSizing {
    /** Lado mayor máximo, en píxeles. */
    const val MAX_SIDE = 1600
    const val JPEG_QUALITY = 80

    /** Potencia de 2 más grande que deja el lado mayor en [maxSide] o más (decodificación barata). */
    fun sampleSize(width: Int, height: Int, maxSide: Int = MAX_SIDE): Int {
        var sample = 1
        while (max(width, height) / (sample * 2) >= maxSide) sample *= 2
        return sample
    }

    /** Tamaño final con la misma proporción y el lado mayor en [maxSide] como máximo (nunca agranda). */
    fun target(width: Int, height: Int, maxSide: Int = MAX_SIDE): Pair<Int, Int> {
        val longest = max(width, height)
        if (longest <= maxSide) return width to height
        val scale = maxSide.toDouble() / longest
        return max(1, (width * scale).roundToInt()) to max(1, (height * scale).roundToInt())
    }

    fun rotationDegrees(exifOrientation: Int): Int = when (exifOrientation) {
        ExifInterface.ORIENTATION_ROTATE_90, ExifInterface.ORIENTATION_TRANSPOSE -> 90
        ExifInterface.ORIENTATION_ROTATE_180, ExifInterface.ORIENTATION_FLIP_VERTICAL -> 180
        ExifInterface.ORIENTATION_ROTATE_270, ExifInterface.ORIENTATION_TRANSVERSE -> 270
        else -> 0
    }
}

class PhotoProcessor {
    /** Lee [source] (captura de CameraX), escribe [destination] achicada y sin metadatos y borra [source]. */
    fun compress(source: File, destination: File): Boolean = try {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(source.path, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) {
            false
        } else {
            val options = BitmapFactory.Options().apply { inSampleSize = PhotoSizing.sampleSize(bounds.outWidth, bounds.outHeight) }
            val decoded = BitmapFactory.decodeFile(source.path, options)
            if (decoded == null) {
                false
            } else {
                val orientation = ExifInterface(source.path).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
                val (w, h) = PhotoSizing.target(decoded.width, decoded.height)
                var bitmap = if (w != decoded.width || h != decoded.height) Bitmap.createScaledBitmap(decoded, w, h, true) else decoded
                val degrees = PhotoSizing.rotationDegrees(orientation)
                if (degrees != 0) bitmap = Bitmap.createBitmap(bitmap, 0, 0, bitmap.width, bitmap.height, Matrix().apply { postRotate(degrees.toFloat()) }, true)
                destination.parentFile?.mkdirs()
                destination.outputStream().use { bitmap.compress(Bitmap.CompressFormat.JPEG, PhotoSizing.JPEG_QUALITY, it) }
                true
            }
        }
    } catch (_: Exception) {
        false
    } finally {
        source.delete()
    }
}
