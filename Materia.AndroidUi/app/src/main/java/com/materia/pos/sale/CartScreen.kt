package com.materia.pos.sale

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Logout
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Remove
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedIconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.materia.pos.data.Product
import com.materia.pos.ui.MoneyField
import com.materia.pos.ui.QuantityField
import com.materia.pos.ui.formatQuantity
import com.materia.pos.ui.formatRupiah
import com.materia.pos.ui.raisedCardColors
import java.math.BigDecimal

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CartScreen(
    state: SaleUiState,
    viewModel: SaleViewModel,
    cashierName: String,
    onScan: () -> Unit,
    onToggleRecording: () -> Unit,
    onSignOut: () -> Unit,
) {
    var editingLineId by rememberSaveable { mutableStateOf<Long?>(null) }
    var confirmClear by rememberSaveable { mutableStateOf(false) }
    var confirmSignOut by rememberSaveable { mutableStateOf(false) }

    // Keeps the total and Bayar reachable while the keyboard is open.
    Scaffold(
        modifier = Modifier.imePadding(),
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("Kasir", fontWeight = FontWeight.Bold)
                        Text(
                            cashierName,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                },
                actions = {
                    if (!state.cart.isEmpty) {
                        IconButton({ confirmClear = true }) {
                            Icon(Icons.Default.DeleteSweep, "Kosongkan keranjang")
                        }
                    }
                    IconButton({ if (state.cart.isEmpty) onSignOut() else confirmSignOut = true }) {
                        Icon(Icons.AutoMirrored.Filled.Logout, "Keluar")
                    }
                },
            )
        },
        bottomBar = { if (!state.cart.isEmpty) TotalBar(state.cart, viewModel::openPayment) },
    ) { padding ->
        Column(
            Modifier
                .fillMaxSize()
                .padding(padding),
        ) {
            SearchBar(state, viewModel, onScan, onToggleRecording)
            StatusArea(state, viewModel::dismissNotice)
            when {
                state.search.query.isNotBlank() -> ProductResults(state.search, viewModel::addProduct)
                state.cart.isEmpty -> EmptyCart()
                else -> LazyColumn(
                    contentPadding = PaddingValues(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    items(state.cart.lines, key = { it.id }) { line ->
                        CartLineCard(
                            line = line,
                            onEdit = { editingLineId = line.id },
                            onQuantityChange = { quantity ->
                                viewModel.updateCart { it.update(line.copy(quantity = quantity)) }
                            },
                        )
                    }
                }
            }
        }
    }

    state.cart.lines.firstOrNull { it.id == editingLineId }?.let { line ->
        LineEditor(
            line = line,
            onChange = { changed -> viewModel.updateCart { it.update(changed) } },
            onRemove = {
                editingLineId = null
                viewModel.updateCart { it.remove(line.id) }
            },
            onDismiss = { editingLineId = null },
        )
    }
    if (confirmClear) {
        ConfirmDialog(
            title = "Kosongkan keranjang?",
            text = "Semua barang dan pengaturan pembayaran akan dihapus.",
            confirmLabel = "Kosongkan",
            onConfirm = {
                confirmClear = false
                viewModel.reset()
            },
            onDismiss = { confirmClear = false },
        )
    }
    if (confirmSignOut) {
        ConfirmDialog(
            title = "Keluar dari akun?",
            text = "Keranjang yang belum disimpan akan hilang.",
            confirmLabel = "Keluar",
            onConfirm = onSignOut,
            onDismiss = { confirmSignOut = false },
        )
    }
}

@Composable
private fun SearchBar(
    state: SaleUiState,
    viewModel: SaleViewModel,
    onScan: () -> Unit,
    onToggleRecording: () -> Unit,
) {
    Row(
        Modifier.padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        OutlinedTextField(
            value = state.search.query,
            onValueChange = viewModel::search,
            modifier = Modifier.weight(1f),
            placeholder = { Text("Nama, SKU, barcode", maxLines = 1, overflow = TextOverflow.Ellipsis) },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
            trailingIcon = {
                if (state.search.query.isNotEmpty()) {
                    IconButton({ viewModel.search("") }) { Icon(Icons.Default.Close, "Hapus pencarian") }
                }
            },
            singleLine = true,
            keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(
                onSearch = { viewModel.submitCode(state.search.query, fromCamera = false) },
            ),
        )
        OutlinedIconButton(onScan, Modifier.size(48.dp)) {
            Icon(Icons.Default.QrCodeScanner, "Pindai barcode")
        }
        OutlinedIconButton(onToggleRecording, Modifier.size(48.dp), enabled = !state.isVoiceBusy) {
            if (state.isRecording) {
                Icon(Icons.Default.Stop, "Berhenti merekam", tint = MaterialTheme.colorScheme.error)
            } else {
                Icon(Icons.Default.Mic, "Pesan dengan suara")
            }
        }
    }
}

/** Fixed height for the progress line, so results do not jump while typing. */
@Composable
private fun StatusArea(state: SaleUiState, onDismissNotice: () -> Unit) {
    Box(
        Modifier
            .padding(horizontal = 16.dp, vertical = 4.dp)
            .fillMaxWidth()
            .height(4.dp),
    ) {
        if (state.search.isLoading || state.isVoiceBusy || state.isRecording) {
            LinearProgressIndicator(
                Modifier.fillMaxWidth(),
                color = if (state.isRecording) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary,
            )
        }
    }
    val activity = when {
        state.isRecording -> "Merekam… sebutkan barangnya, lalu tekan berhenti."
        state.isVoiceBusy -> "Mengenali suara…"
        else -> null
    }
    activity?.let {
        Text(it, Modifier.padding(horizontal = 16.dp), style = MaterialTheme.typography.bodySmall)
    }
    state.notice?.let { NoticeCard(it, onDismissNotice) }
}

@Composable
fun NoticeCard(message: String, onDismiss: () -> Unit) {
    Surface(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 4.dp),
        color = MaterialTheme.colorScheme.errorContainer,
        contentColor = MaterialTheme.colorScheme.onErrorContainer,
        shape = MaterialTheme.shapes.medium,
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                message,
                Modifier
                    .weight(1f)
                    .padding(12.dp),
            )
            IconButton(onDismiss) { Icon(Icons.Default.Close, "Tutup pesan") }
        }
    }
}

@Composable
fun ProductResults(search: ProductSearch, onPick: (Product) -> Unit) {
    if (search.error != null || (search.results.isEmpty() && !search.isLoading)) {
        CenteredMessage(search.error ?: "Tidak ada produk untuk \"${search.query}\".")
        return
    }
    LazyColumn(Modifier.imePadding(), contentPadding = PaddingValues(bottom = 16.dp)) {
        items(search.results, key = { it.id }) { product ->
            ListItem(
                modifier = Modifier.clickable { onPick(product) },
                colors = ListItemDefaults.colors(containerColor = Color.Transparent),
                headlineContent = { Text(product.name, fontWeight = FontWeight.Medium) },
                supportingContent = {
                    val colors = product.variants?.size ?: 0
                    Text("${product.sku} · ${product.baseUnit}" + if (colors > 0) " · $colors warna" else "")
                },
                trailingContent = {
                    Text(product.salePrice.formatRupiah(), style = MaterialTheme.typography.bodyLarge)
                },
            )
            HorizontalDivider()
        }
    }
}

@Composable
private fun EmptyCart() =
    CenteredMessage("Keranjang masih kosong.\nCari produk, pindai barcode, atau sebutkan pesanan.")

@Composable
fun CenteredMessage(text: String) {
    Box(
        Modifier
            .fillMaxSize()
            .imePadding()
            .padding(32.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(text, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun CartLineCard(line: CartLine, onEdit: () -> Unit, onQuantityChange: (BigDecimal) -> Unit) {
    Card(onClick = onEdit, colors = raisedCardColors()) {
        Column(Modifier.padding(start = 16.dp, top = 12.dp, end = 8.dp, bottom = 8.dp)) {
            Text(line.product.name, fontWeight = FontWeight.SemiBold)
            Text(
                listOfNotNull(
                    line.variant?.colorName,
                    "${line.unitPrice.formatRupiah()} / ${line.unitName}",
                ).joinToString(" · "),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    line.total.formatRupiah(),
                    Modifier.weight(1f),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
                IconButton({ onQuantityChange(line.quantity - BigDecimal.ONE) }) {
                    if (line.quantity <= BigDecimal.ONE) {
                        Icon(Icons.Default.DeleteOutline, "Hapus ${line.product.name}")
                    } else {
                        Icon(Icons.Default.Remove, "Kurangi ${line.product.name}")
                    }
                }
                Text(
                    line.quantity.formatQuantity(),
                    Modifier.widthIn(min = 32.dp),
                    textAlign = TextAlign.Center,
                    style = MaterialTheme.typography.titleMedium,
                )
                IconButton({ onQuantityChange(line.quantity + BigDecimal.ONE) }) {
                    Icon(Icons.Default.Add, "Tambah ${line.product.name}")
                }
            }
        }
    }
}

@Composable
private fun TotalBar(cart: Cart, onPay: () -> Unit) {
    Surface(shadowElevation = 8.dp, color = MaterialTheme.colorScheme.surfaceContainer) {
        Row(
            Modifier
                .navigationBarsPadding()
                .padding(16.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f)) {
                Text(
                    "${cart.lines.size} barang",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    cart.grandTotal.formatRupiah(),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
            }
            Button(onPay, Modifier.height(52.dp).widthIn(min = 128.dp)) { Text("Bayar") }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun LineEditor(
    line: CartLine,
    onChange: (CartLine) -> Unit,
    onRemove: () -> Unit,
    onDismiss: () -> Unit,
) {
    ModalBottomSheet(onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(
            Modifier
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 24.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(line.product.name, style = MaterialTheme.typography.titleLarge)
            if (line.product.sellableUnits.size > 1) {
                ChipGroup("Satuan") {
                    line.product.sellableUnits.forEach { unit ->
                        FilterChip(
                            selected = unit.unitName == line.unitName,
                            onClick = { if (unit.unitName != line.unitName) onChange(line.withUnit(unit.unitName)) },
                            label = { Text("${unit.unitName} · ${line.product.priceFor(unit.unitName, line.variant).formatRupiah()}") },
                        )
                    }
                }
            }
            if (!line.product.variants.isNullOrEmpty()) {
                ChipGroup("Warna") {
                    line.product.variants.forEach { variant ->
                        FilterChip(
                            selected = variant.variantId == line.variantId,
                            onClick = { if (variant.variantId != line.variantId) onChange(line.withVariant(variant)) },
                            label = { Text(variant.colorName) },
                        )
                    }
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                QuantityField(line.quantity, { onChange(line.copy(quantity = it)) }, Modifier.weight(1f))
                MoneyField(
                    value = line.unitPrice,
                    onValueChange = { onChange(line.copy(unitPrice = it ?: BigDecimal.ZERO)) },
                    label = "Harga / ${line.unitName}",
                    modifier = Modifier.weight(1.4f),
                    placeholder = "0",
                )
            }
            AmountRow("Total", line.total.formatRupiah(), emphasized = true)
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                TextButton(onRemove, Modifier.weight(1f).height(48.dp)) {
                    Text("Hapus", color = MaterialTheme.colorScheme.error)
                }
                Button(onDismiss, Modifier.weight(1f).height(48.dp)) { Text("Selesai") }
            }
        }
    }
}

@Composable
fun ChipGroup(label: String, chips: @Composable () -> Unit) {
    Column {
        Text(
            label,
            style = MaterialTheme.typography.labelLarge,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        // Some paints come in 60 colors: wrap them, and scroll the group instead of the whole form.
        FlowRow(
            Modifier
                .heightIn(max = 168.dp)
                .verticalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) { chips() }
    }
}

@Composable
fun ConfirmDialog(
    title: String,
    text: String,
    confirmLabel: String,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = { Text(text) },
        confirmButton = {
            TextButton(onConfirm) { Text(confirmLabel, color = MaterialTheme.colorScheme.error) }
        },
        dismissButton = { TextButton(onDismiss) { Text("Batal") } },
    )
}
