package com.materia.pos.sale

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.materia.pos.data.Customer
import com.materia.pos.data.PaymentMethod
import com.materia.pos.ui.MoneyField
import com.materia.pos.ui.formatRupiah
import com.materia.pos.ui.formatThousands
import com.materia.pos.ui.raisedCardColors
import java.math.BigDecimal

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PaymentScreen(state: SaleUiState, viewModel: SaleViewModel) {
    val cart = state.cart
    var choosingCustomer by rememberSaveable { mutableStateOf(false) }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Pembayaran", fontWeight = FontWeight.Bold) },
                navigationIcon = {
                    IconButton(viewModel::closePayment, enabled = !state.isFinalizing) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, "Kembali ke keranjang")
                    }
                },
            )
        },
        bottomBar = { FinalizeBar(state, viewModel::finalizeSale) },
    ) { padding ->
        Column(
            Modifier
                .fillMaxSize()
                .padding(padding)
                .verticalScroll(rememberScrollState())
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Section {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("Pelanggan", color = MaterialTheme.colorScheme.onSurfaceVariant)
                        Text(
                            cart.customer?.name ?: "Walk-in (Umum)",
                            style = MaterialTheme.typography.titleMedium,
                        )
                        cart.customer?.debtText?.let { Text(it, style = MaterialTheme.typography.bodySmall) }
                    }
                    TextButton({ choosingCustomer = true }) { Text("Ganti") }
                }
                SwitchRow("Perlu pengiriman", cart.isDeliveryRequired, enabled = cart.customer != null) { on ->
                    viewModel.updateCart { it.withDelivery(on) }
                }
                SwitchRow("Bon (bayar sebagian)", cart.isCredit, enabled = cart.customer != null) { on ->
                    viewModel.updateCart { it.withCredit(on) }
                }
                if (cart.customer == null) {
                    Text(
                        "Pengiriman dan bon hanya untuk pelanggan terdaftar.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            Section {
                AmountRow("Subtotal", cart.subtotal.formatRupiah())
                MoneyField(
                    value = cart.discount,
                    onValueChange = { value ->
                        viewModel.updateCart { it.copy(discount = value ?: BigDecimal.ZERO) }
                    },
                    label = "Diskon",
                    modifier = Modifier.fillMaxWidth(),
                    placeholder = "0",
                    supportingText = "Dibatasi sebesar subtotal.".takeIf { cart.discount > cart.subtotal },
                )
                SwitchRow("PPN 11%", cart.taxEnabled) { on ->
                    viewModel.updateCart { it.copy(taxEnabled = on) }
                }
                if (cart.taxEnabled) AmountRow("Nilai PPN", cart.tax.formatRupiah())
            }

            Section {
                ChipGroup("Metode pembayaran") {
                    PaymentMethod.entries.forEach { method ->
                        FilterChip(
                            selected = cart.paymentMethod == method,
                            onClick = { viewModel.updateCart { it.copy(paymentMethod = method) } },
                            label = { Text(method.label) },
                        )
                    }
                }
                if (cart.isCredit) {
                    MoneyField(
                        value = cart.downPayment,
                        onValueChange = { value ->
                            viewModel.updateCart { it.copy(downPayment = value ?: BigDecimal.ZERO) }
                        },
                        label = "Uang muka (DP)",
                        modifier = Modifier.fillMaxWidth(),
                        placeholder = "0",
                        supportingText = "Dibatasi sebesar total.".takeIf { cart.downPayment > cart.grandTotal },
                    )
                    AmountRow("Sisa piutang", cart.outstanding.formatRupiah(), emphasized = true)
                } else if (cart.paymentMethod == PaymentMethod.Cash) {
                    MoneyField(
                        value = cart.cashTendered,
                        onValueChange = { value -> viewModel.updateCart { it.copy(cashTendered = value) } },
                        label = "Uang diterima",
                        modifier = Modifier.fillMaxWidth(),
                        placeholder = cart.grandTotal.formatThousands(),
                        supportingText = if (cart.isCashInsufficient) {
                            "Uang diterima kurang dari total."
                        } else {
                            "Kosongkan jika uangnya pas."
                        },
                        isError = cart.isCashInsufficient,
                    )
                    if (cart.change.signum() > 0) {
                        AmountRow("Kembalian", cart.change.formatRupiah(), emphasized = true)
                    }
                }
            }
        }
    }

    if (choosingCustomer) {
        CustomerPicker(
            search = state.customers,
            onSearch = viewModel::searchCustomers,
            onPick = { customer ->
                choosingCustomer = false
                viewModel.updateCart { it.withCustomer(customer) }
            },
            onDismiss = { choosingCustomer = false },
        )
    }
    if (state.isOutcomeUnknown) {
        OutcomeUnknownDialog(
            total = cart.grandTotal,
            onRecorded = viewModel::reset,
            onNotRecorded = viewModel::confirmNotRecorded,
        )
    }
}

private val Customer.debtText: String?
    get() = outstandingDebt.takeIf { it.signum() > 0 }?.let { "Piutang ${it.formatRupiah()}" }

@Composable
private fun Section(content: @Composable () -> Unit) {
    Card(Modifier.fillMaxWidth(), colors = raisedCardColors()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { content() }
    }
}

@Composable
private fun SwitchRow(
    label: String,
    checked: Boolean,
    enabled: Boolean = true,
    onCheckedChange: (Boolean) -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .height(48.dp)
            .toggleable(checked, enabled, Role.Switch, onValueChange = onCheckedChange),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            label,
            color = if (enabled) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Switch(checked, onCheckedChange = null, enabled = enabled)
    }
}

@Composable
private fun FinalizeBar(state: SaleUiState, onFinalize: () -> Unit) {
    Surface(shadowElevation = 8.dp, color = MaterialTheme.colorScheme.surfaceContainer) {
        Column(
            Modifier
                .navigationBarsPadding()
                .imePadding()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            state.finalizeError?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            AmountRow("Total", state.cart.grandTotal.formatRupiah(), emphasized = true)
            Button(
                onClick = onFinalize,
                enabled = state.cart.canFinalize && !state.isFinalizing,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(52.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = MaterialTheme.colorScheme.tertiary,
                    contentColor = MaterialTheme.colorScheme.onTertiary,
                ),
            ) {
                if (state.isFinalizing) {
                    CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
                } else {
                    Text(if (state.cart.isCredit) "Simpan bon" else "Selesaikan penjualan")
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CustomerPicker(
    search: CustomerSearch,
    onSearch: (String) -> Unit,
    onPick: (Customer?) -> Unit,
    onDismiss: () -> Unit,
) {
    LaunchedEffect(Unit) { onSearch("") }
    val transparent = ListItemDefaults.colors(containerColor = Color.Transparent)
    ModalBottomSheet(onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxSize()) {
            OutlinedTextField(
                value = search.query,
                onValueChange = onSearch,
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp),
                label = { Text("Cari pelanggan") },
                singleLine = true,
            )
            LazyColumn(Modifier.padding(top = 8.dp)) {
                item {
                    ListItem(
                        modifier = Modifier.clickable { onPick(null) },
                        colors = transparent,
                        headlineContent = { Text("Walk-in (Umum)") },
                    )
                    HorizontalDivider()
                }
                items(search.results, key = { it.id }) { customer ->
                    ListItem(
                        modifier = Modifier.clickable { onPick(customer) },
                        colors = transparent,
                        headlineContent = { Text(customer.name) },
                        supportingContent = {
                            Text(listOfNotNull(customer.phone.ifBlank { null }, customer.debtText).joinToString(" · "))
                        },
                    )
                    HorizontalDivider()
                }
                val message = search.error
                    ?: "Pelanggan tidak ditemukan.".takeIf { search.results.isEmpty() && !search.isLoading }
                message?.let { item { Text(it, Modifier.padding(16.dp)) } }
            }
        }
    }
}

/** Not dismissible: retrying blindly could record the same sale twice. */
@Composable
private fun OutcomeUnknownDialog(total: BigDecimal, onRecorded: () -> Unit, onNotRecorded: () -> Unit) {
    AlertDialog(
        onDismissRequest = {},
        title = { Text("Cek dulu transaksi ini") },
        text = {
            Text(
                "Server tidak memberi jawaban yang jelas, jadi penjualan ${total.formatRupiah()} ini mungkin " +
                    "sudah tersimpan. Buka Daftar Penjualan di web dan cari transaksi ini sebelum mengulang.",
            )
        },
        confirmButton = { TextButton(onNotRecorded) { Text("Belum ada, coba lagi") } },
        dismissButton = { TextButton(onRecorded) { Text("Sudah tersimpan") } },
    )
}
