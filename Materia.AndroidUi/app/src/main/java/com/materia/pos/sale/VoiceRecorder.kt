package com.materia.pos.sale

import android.content.Context
import android.media.MediaRecorder
import android.os.Build
import android.util.Base64
import com.materia.pos.data.TranscribeRequest
import java.io.File

/** Records one spoken order at a time. The clip is deleted as soon as it has been read. */
interface VoiceRecorder {
    /** Returns false when the microphone is unavailable. [onLimit] fires at the time limit. */
    fun start(onLimit: () -> Unit): Boolean

    /** Returns the recording, or null when nothing usable was captured. */
    fun stop(): TranscribeRequest?

    fun cancel()
}

class MediaVoiceRecorder(private val context: Context) : VoiceRecorder {
    private val file = File(context.cacheDir, "voice-order.m4a")
    private var recorder: MediaRecorder? = null

    override fun start(onLimit: () -> Unit): Boolean {
        cancel()
        val next = newRecorder()
        recorder = next
        return runCatching {
            next.setAudioSource(MediaRecorder.AudioSource.VOICE_RECOGNITION)
            next.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            next.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            next.setAudioChannels(1)
            next.setAudioSamplingRate(16_000)
            next.setAudioEncodingBitRate(32_000)
            next.setMaxDuration(MAX_DURATION_MS)
            next.setOutputFile(file.path)
            next.setOnInfoListener { _, what, _ ->
                if (what == MediaRecorder.MEDIA_RECORDER_INFO_MAX_DURATION_REACHED) onLimit()
            }
            next.prepare()
            next.start()
        }.onFailure { cancel() }.isSuccess
    }

    override fun stop(): TranscribeRequest? {
        // MediaRecorder.stop() throws when it is stopped before any audio arrived.
        val stopped = runCatching { recorder?.stop() != null }.getOrDefault(false)
        val audio = if (stopped && file.exists()) file.readBytes() else ByteArray(0)
        cancel()
        if (audio.isEmpty()) return null
        return TranscribeRequest(Base64.encodeToString(audio, Base64.NO_WRAP), "audio/mp4")
    }

    override fun cancel() {
        recorder?.release()
        recorder = null
        file.delete()
    }

    private fun newRecorder() =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            MediaRecorder(context)
        } else {
            @Suppress("DEPRECATION")
            MediaRecorder()
        }

    private companion object {
        const val MAX_DURATION_MS = 30_000
    }
}
