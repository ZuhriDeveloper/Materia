package com.materia.pos.ui

import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.input.OffsetMapping
import androidx.compose.ui.text.input.TransformedText
import androidx.compose.ui.text.input.VisualTransformation
import java.math.BigDecimal
import java.math.RoundingMode

/** `12500` → `12.500`. Rounds to whole rupiah, like the web client. */
fun BigDecimal.formatThousands(): String {
    val digits = setScale(0, RoundingMode.HALF_UP).toPlainString()
    val sign = if (digits.startsWith("-")) "-" else ""
    return sign + groupThousands(digits.removePrefix("-"))
}

fun BigDecimal.formatRupiah(): String = "Rp ${formatThousands()}"

/** At most three decimals and no trailing zeros: `2.500` → `2,5`. */
fun BigDecimal.formatQuantity(): String =
    setScale(3, RoundingMode.HALF_UP).stripTrailingZeros().toPlainString().replace('.', ',')

/** Accepts both `2,5` and `2.5`; null for anything that is not a positive number. */
fun parseQuantity(text: String): BigDecimal? =
    text.trim().replace(',', '.').toBigDecimalOrNull()
        ?.setScale(3, RoundingMode.HALF_UP)?.stripTrailingZeros()
        ?.takeIf { it.signum() > 0 }

private fun groupThousands(digits: String): String =
    digits.reversed().chunked(3).joinToString(".").reversed()

/** Shows thousands separators while the field itself holds plain digits. */
object ThousandsTransformation : VisualTransformation {
    override fun filter(text: AnnotatedString): TransformedText {
        val digits = text.text
        val mapping = object : OffsetMapping {
            override fun originalToTransformed(offset: Int): Int =
                offset + separators(digits.length) - separators(digits.length - offset)

            override fun transformedToOriginal(offset: Int): Int =
                (0..digits.length).last { originalToTransformed(it) <= offset }
        }
        return TransformedText(AnnotatedString(groupThousands(digits)), mapping)
    }

    /** Separators inside the last [digitCount] digits. */
    private fun separators(digitCount: Int) = if (digitCount == 0) 0 else (digitCount - 1) / 3
}
