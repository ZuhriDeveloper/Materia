package com.materia.pos

import androidx.compose.ui.text.AnnotatedString
import com.materia.pos.ui.ThousandsTransformation
import com.materia.pos.ui.formatQuantity
import com.materia.pos.ui.formatRupiah
import com.materia.pos.ui.parseQuantity
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class FormatTest {
    @Test
    fun `rupiah uses dots for thousands`() {
        assertEquals("Rp 0", dec("0").formatRupiah())
        assertEquals("Rp 950", dec("950").formatRupiah())
        assertEquals("Rp 1.234.568", dec("1234567.50").formatRupiah())
    }

    @Test
    fun `quantities drop trailing zeros`() {
        assertEquals("2", dec("2.000").formatQuantity())
        assertEquals("100", dec("100").formatQuantity())
        assertEquals("2,5", dec("2.500").formatQuantity())
    }

    @Test
    fun `quantities accept comma and dot but not zero or text`() {
        assertAmount("2.5", parseQuantity("2,5"))
        assertAmount("2.5", parseQuantity(" 2.5 "))
        assertNull(parseQuantity("0"))
        assertNull(parseQuantity("-1"))
        assertNull(parseQuantity("dua"))
    }

    @Test
    fun `cursor offsets map both ways for every length`() {
        for (length in 0..10) {
            val transformed = ThousandsTransformation.filter(AnnotatedString("1".repeat(length)))
            val mapping = transformed.offsetMapping
            assertEquals(0, mapping.originalToTransformed(0))
            assertEquals(transformed.text.length, mapping.originalToTransformed(length))
            for (offset in 0..length) {
                assertEquals(offset, mapping.transformedToOriginal(mapping.originalToTransformed(offset)))
            }
        }
    }
}
