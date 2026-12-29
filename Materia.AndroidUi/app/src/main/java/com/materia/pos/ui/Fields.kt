package com.materia.pos.ui

import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import java.math.BigDecimal
import java.math.RoundingMode

/** Whole-rupiah input. An empty field reports null. */
@Composable
fun MoneyField(
    value: BigDecimal?,
    onValueChange: (BigDecimal?) -> Unit,
    label: String,
    modifier: Modifier = Modifier,
    placeholder: String? = null,
    supportingText: String? = null,
    isError: Boolean = false,
    enabled: Boolean = true,
) {
    OutlinedTextField(
        value = value?.takeIf { it.signum() > 0 }?.setScale(0, RoundingMode.HALF_UP)?.toPlainString().orEmpty(),
        onValueChange = { text ->
            val digits = text.filter { it in '0'..'9' }.take(MAX_DIGITS)
            onValueChange(digits.toBigDecimalOrNull())
        },
        modifier = modifier,
        label = { Text(label) },
        placeholder = placeholder?.let { { Text(it) } },
        prefix = { Text("Rp ") },
        supportingText = supportingText?.let { { Text(it) } },
        isError = isError,
        enabled = enabled,
        singleLine = true,
        visualTransformation = ThousandsTransformation,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number, imeAction = ImeAction.Done),
    )
}

/** Reports only valid quantities; while the text is unusable the last valid one stands. */
@Composable
fun QuantityField(
    value: BigDecimal,
    onValueChange: (BigDecimal) -> Unit,
    modifier: Modifier = Modifier,
    label: String = "Jumlah",
) {
    var text by remember { mutableStateOf(value.formatQuantity()) }
    // Follow changes made elsewhere (the +/- buttons) without fighting what is being typed.
    val parsed = parseQuantity(text)
    var lastReported by remember { mutableStateOf(value) }
    if (value.compareTo(lastReported) != 0) {
        lastReported = value
        text = value.formatQuantity()
    }
    OutlinedTextField(
        value = text,
        onValueChange = { new ->
            text = new
            parseQuantity(new)?.let {
                lastReported = it
                onValueChange(it)
            }
        },
        modifier = modifier,
        label = { Text(label) },
        isError = parsed == null,
        singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal, imeAction = ImeAction.Done),
    )
}

private const val MAX_DIGITS = 12
