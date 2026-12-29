package com.materia.pos.sale

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SuggestionChip
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.materia.pos.ui.QuantityField
import com.materia.pos.ui.raisedCardColors

/** Nothing spoken reaches the cart until the cashier has confirmed it here. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun VoiceReviewScreen(state: SaleUiState, review: VoiceReview, viewModel: SaleViewModel) {
    var transcript by remember(review.transcript) { mutableStateOf(review.transcript) }
    var searchingLineId by rememberSaveable { mutableStateOf<Int?>(null) }

    Scaffold(
        modifier = Modifier.imePadding(),
        topBar = {
            TopAppBar(
                title = { Text("Tinjau pesanan suara", fontWeight = FontWeight.Bold) },
                navigationIcon = {
                    IconButton(viewModel::dismissVoice) { Icon(Icons.Default.Close, "Batal") }
                },
            )
        },
        bottomBar = {
            Surface(shadowElevation = 8.dp, color = MaterialTheme.colorScheme.surfaceContainer) {
                Button(
                    onClick = viewModel::confirmVoice,
                    enabled = review.readyLines.isNotEmpty() && !state.isVoiceBusy,
                    modifier = Modifier
                        .navigationBarsPadding()
                        .padding(16.dp)
                        .fillMaxWidth()
                        .height(52.dp),
                ) { Text("Tambah ${review.readyLines.size} barang ke keranjang") }
            }
        },
    ) { padding ->
        LazyColumn(
            Modifier
                .fillMaxSize()
                .padding(padding),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            item {
                OutlinedTextField(
                    value = transcript,
                    onValueChange = { transcript = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("Yang terdengar") },
                )
                TextButton(
                    onClick = { viewModel.rematch(transcript) },
                    enabled = transcript.isNotBlank() && !state.isVoiceBusy,
                ) { Text("Cocokkan ulang") }
                if (state.isVoiceBusy) LinearProgressIndicator(Modifier.fillMaxWidth())
                state.notice?.let { NoticeCard(it, viewModel::dismissNotice) }
                when {
                    review.lines.isEmpty() ->
                        Text("Tidak ada barang yang dikenali. Perbaiki teks di atas, lalu cocokkan ulang.")

                    review.readyLines.size < review.lines.size ->
                        Text("Pilih produk untuk baris yang belum ketemu. Baris tanpa produk tidak ditambahkan.")
                }
            }
            // A rematch reuses line ids, so the transcript is part of the key to reset the fields.
            items(review.lines, key = { "${review.transcript}#${it.id}" }) { line ->
                VoiceLineCard(line, viewModel, onSearch = { searchingLineId = line.id })
            }
        }
    }

    searchingLineId?.let { lineId ->
        val close = {
            searchingLineId = null
            viewModel.search("")
        }
        ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
            Column(Modifier.fillMaxSize()) {
                OutlinedTextField(
                    value = state.search.query,
                    onValueChange = viewModel::search,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp),
                    label = { Text("Cari produk") },
                    singleLine = true,
                )
                if (state.search.query.isNotBlank()) {
                    ProductResults(state.search) { product ->
                        viewModel.updateVoiceLine(lineId) { it.copy(product = product) }
                        close()
                    }
                }
            }
        }
    }
}

@Composable
private fun VoiceLineCard(line: VoiceLine, viewModel: SaleViewModel, onSearch: () -> Unit) {
    Card(colors = raisedCardColors()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(
                        "\"${line.spokenName}\"" + (line.unit?.let { " · $it" } ?: ""),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Text(
                        line.product?.name ?: "Produk belum dipilih",
                        fontWeight = FontWeight.SemiBold,
                        color = if (line.product == null) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.onSurface
                        },
                    )
                }
                IconButton({ viewModel.removeVoiceLine(line.id) }) {
                    Icon(Icons.Default.DeleteOutline, "Hapus baris ${line.spokenName}")
                }
            }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                QuantityField(
                    line.quantity,
                    { quantity -> viewModel.updateVoiceLine(line.id) { it.copy(quantity = quantity) } },
                    Modifier.width(112.dp),
                    label = "Jumlah",
                )
                // The cart takes base units, so say which one this quantity will mean.
                line.product?.let { Text(it.sellableUnits.first().unitName, Modifier.weight(1f)) }
                TextButton(onSearch) { Text(if (line.product == null) "Cari produk" else "Ganti produk") }
            }
            if (line.product == null && line.candidates.isNotEmpty()) {
                ChipGroup("Mungkin") {
                    line.candidates.take(3).forEach { candidate ->
                        SuggestionChip(
                            onClick = { viewModel.pickCandidate(line.id, candidate) },
                            label = { Text(candidate.name) },
                        )
                    }
                }
            }
        }
    }
}
