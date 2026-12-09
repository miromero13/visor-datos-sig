package com.visordatossig.alerta.report

import androidx.exifinterface.media.ExifInterface
import org.junit.Assert.assertEquals
import org.junit.Test

/** La foto se achica en el teléfono antes de encolarla (PT-23). */
class PhotoSizingTest {

    @Test
    fun targetKeepsTheAspectRatioWithTheLongestSideCapped() {
        assertEquals(1600 to 1200, PhotoSizing.target(4000, 3000))
        assertEquals(900 to 1600, PhotoSizing.target(2250, 4000))
    }

    @Test
    fun smallPhotosAreNeverEnlarged() {
        assertEquals(1200 to 800, PhotoSizing.target(1200, 800))
        assertEquals(1600 to 1600, PhotoSizing.target(1600, 1600))
    }

    @Test
    fun sampleSizeDecodesCheaplyWithoutGoingBelowTheTarget() {
        assertEquals(2, PhotoSizing.sampleSize(4000, 3000))
        assertEquals(4, PhotoSizing.sampleSize(8000, 6000))
        assertEquals(1, PhotoSizing.sampleSize(3000, 2000))
        assertEquals(1, PhotoSizing.sampleSize(1000, 800))
    }

    @Test
    fun exifOrientationBecomesPixelRotation() {
        assertEquals(0, PhotoSizing.rotationDegrees(ExifInterface.ORIENTATION_NORMAL))
        assertEquals(90, PhotoSizing.rotationDegrees(ExifInterface.ORIENTATION_ROTATE_90))
        assertEquals(180, PhotoSizing.rotationDegrees(ExifInterface.ORIENTATION_ROTATE_180))
        assertEquals(270, PhotoSizing.rotationDegrees(ExifInterface.ORIENTATION_ROTATE_270))
    }
}
