package com.materia.pos.sale

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.google.mlkit.common.MlKitException
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import kotlinx.coroutines.launch

/** Connects the sale screens to the view model, the camera scanner, the microphone and printing. */
@Composable
fun SaleRoute(viewModel: SaleViewModel, cashierName: String, onSignOut: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    val microphonePermission = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { granted ->
        if (granted) {
            viewModel.startRecording()
        } else {
            viewModel.showNotice("Izin mikrofon diperlukan untuk pesanan suara.")
        }
    }

    // Never keep the microphone open behind another app.
    LifecycleEventEffect(Lifecycle.Event.ON_STOP) {
        if (state.isRecording) viewModel.cancelRecording()
    }

    val completed = state.completed
    val review = state.voiceReview
    when {
        completed != null -> {
            var isPreparingPrint by remember { mutableStateOf(false) }
            BackHandler(onBack = viewModel::reset)
            CompletedScreen(
                sale = completed,
                isPreparingPrint = isPreparingPrint,
                onPrint = {
                    if (!isPreparingPrint) {
                        isPreparingPrint = true
                        scope.launch {
                            val document = viewModel.printDocument(completed)
                            isPreparingPrint = false
                            printDocument(context, document)
                        }
                    }
                },
                onNewSale = viewModel::reset,
            )
        }

        review != null -> {
            BackHandler(onBack = viewModel::dismissVoice)
            VoiceReviewScreen(state, review, viewModel)
        }

        state.step == SaleStep.Payment -> {
            BackHandler(onBack = viewModel::closePayment)
            PaymentScreen(state, viewModel)
        }

        else -> {
            BackHandler(enabled = state.search.query.isNotEmpty()) { viewModel.search("") }
            CartScreen(
                state = state,
                viewModel = viewModel,
                cashierName = cashierName,
                onScan = {
                    GmsBarcodeScanning.getClient(context).startScan()
                        .addOnSuccessListener { code ->
                            code.rawValue?.let { viewModel.submitCode(it, fromCamera = true) }
                        }
                        .addOnFailureListener { error ->
                            val unavailable = (error as? MlKitException)?.errorCode == MlKitException.UNAVAILABLE
                            viewModel.showNotice(
                                if (unavailable) {
                                    "Pemindai sedang disiapkan. Coba lagi sebentar."
                                } else {
                                    "Pemindai kamera tidak bisa dibuka."
                                },
                            )
                        }
                },
                onToggleRecording = {
                    when {
                        state.isRecording -> viewModel.stopRecording()
                        ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                            PackageManager.PERMISSION_GRANTED -> viewModel.startRecording()

                        else -> microphonePermission.launch(Manifest.permission.RECORD_AUDIO)
                    }
                },
                onSignOut = onSignOut,
            )
        }
    }
}
