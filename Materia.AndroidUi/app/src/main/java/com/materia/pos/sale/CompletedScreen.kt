package com.materia.pos.sale

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.automirrored.filled.ReceiptLong
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.materia.pos.ui.formatRupiah
import java.time.format.DateTimeFormatter
import java.util.Locale

private val DateFormat = DateTimeFormatter.ofPattern("dd MMM yyyy, HH:mm", Locale.forLanguageTag("id-ID"))

@Composable
fun CompletedScreen(
    sale: CompletedSale,
    isPreparingPrint: Boolean,
    onPrint: () -> Unit,
    onNewSale: () -> Unit,
) {
    val result = sale.result
    Column(
        Modifier
            .fillMaxSize()
            .safeDrawingPadding()
            .verticalScroll(rememberScrollState())
            .padding(24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
    ) {
        Icon(
            if (result.isCredit) Icons.AutoMirrored.Filled.ReceiptLong else Icons.Default.CheckCircle,
            contentDescription = null,
            modifier = Modifier.size(72.dp),
            tint = if (result.isCredit) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.tertiary,
        )
        Text(
            if (result.isCredit) "Bon tercatat" else "Penjualan berhasil",
            style = MaterialTheme.typography.headlineSmall,
            fontWeight = FontWeight.Bold,
        )
        Text(
            "${result.referenceNo}\n${DateFormat.format(sale.issuedAt)}",
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
        Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            HorizontalDivider()
            AmountRow("Pelanggan", sale.customerName)
            AmountRow("Total", result.grandTotal.formatRupiah())
            AmountRow("Dibayar (${sale.cart.paymentMethod.label})", result.amountPaid.formatRupiah())
            if (result.isCredit) {
                AmountRow("Sisa piutang", result.outstandingAmount.formatRupiah(), emphasized = true)
            } else if (result.change.signum() > 0) {
                AmountRow("Kembalian", result.change.formatRupiah(), emphasized = true)
            }
            HorizontalDivider()
        }
        Button(onNewSale, Modifier.fillMaxWidth().height(52.dp)) { Text("Transaksi baru") }
        OutlinedButton(onPrint, Modifier.fillMaxWidth().height(52.dp), enabled = !isPreparingPrint) {
            Icon(Icons.Default.Print, contentDescription = null, Modifier.padding(end = 8.dp))
            Text(if (sale.isDeliveryNote) "Cetak surat jalan" else "Cetak bon")
        }
    }
}

@Composable
fun AmountRow(label: String, value: String, modifier: Modifier = Modifier, emphasized: Boolean = false) {
    val style = if (emphasized) MaterialTheme.typography.titleLarge else MaterialTheme.typography.bodyLarge
    Row(
        modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(label, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, style = style, fontWeight = if (emphasized) FontWeight.Bold else FontWeight.Medium)
    }
}
