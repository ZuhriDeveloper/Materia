// Materia PoS — voice order recorder.
//
// Captures the cashier's spoken shopping list with MediaRecorder and hands it to C# as
// base64. The audio is never stored here or on the server — it is forwarded to the
// speech-to-text provider and discarded.
//
// Requires a secure context (HTTPS, or localhost during development); getUserMedia is
// unavailable otherwise.

// Ordered by preference: Opus in WebM is small and widely supported, the rest are fallbacks
// for browsers that refuse it (notably Safari, which prefers MP4/AAC).
const PREFERRED_TYPES = [
    'audio/webm;codecs=opus',
    'audio/webm',
    'audio/ogg;codecs=opus',
    'audio/mp4',
];

const MAX_DURATION_MS = 30000;

let recorder = null;
let stream = null;
let chunks = [];
let autoStopTimer = null;

function pickMimeType() {
    if (typeof MediaRecorder === 'undefined') return null;
    for (const type of PREFERRED_TYPES) {
        if (MediaRecorder.isTypeSupported(type)) return type;
    }
    return '';  // let the browser choose
}

export function isSupported() {
    return typeof MediaRecorder !== 'undefined'
        && !!navigator.mediaDevices
        && typeof navigator.mediaDevices.getUserMedia === 'function';
}

/**
 * Opens the microphone and starts recording.
 * Returns { ok: true } or { ok: false, error: '<message for the cashier>' }.
 */
export async function start() {
    if (!isSupported()) {
        return {
            ok: false,
            error: window.isSecureContext === false
                ? 'Mikrofon butuh koneksi aman (HTTPS).'
                : 'Browser ini tidak mendukung perekaman suara. Coba Chrome atau Edge.',
        };
    }

    if (recorder && recorder.state === 'recording') {
        return { ok: true };  // already recording; treat as idempotent
    }

    try {
        stream = await navigator.mediaDevices.getUserMedia({
            audio: {
                // A hardware store is noisy — let the browser clean the signal up.
                echoCancellation: true,
                noiseSuppression: true,
                autoGainControl: true,
            },
        });
    } catch (err) {
        return { ok: false, error: describeMicError(err) };
    }

    try {
        const mimeType = pickMimeType();
        recorder = mimeType ? new MediaRecorder(stream, { mimeType }) : new MediaRecorder(stream);
    } catch {
        releaseStream();
        return { ok: false, error: 'Gagal memulai perekaman di browser ini.' };
    }

    chunks = [];
    recorder.ondataavailable = e => {
        if (e.data && e.data.size > 0) chunks.push(e.data);
    };
    recorder.start();

    // Safety net: a forgotten open mic should not record indefinitely.
    autoStopTimer = setTimeout(() => {
        if (recorder && recorder.state === 'recording') recorder.stop();
    }, MAX_DURATION_MS);

    return { ok: true };
}

/**
 * Stops recording and returns { base64, mediaType }, or null when nothing was captured.
 * Always releases the microphone, so the browser's recording indicator turns off.
 */
export async function stop() {
    if (!recorder) {
        releaseStream();
        return null;
    }

    const active = recorder;
    const mediaType = active.mimeType || 'audio/webm';

    const finished = new Promise(resolve => {
        active.onstop = () => resolve();
    });

    if (active.state !== 'inactive') active.stop();
    await finished;

    clearAutoStop();
    releaseStream();
    recorder = null;

    const captured = chunks;
    chunks = [];
    if (captured.length === 0) return null;

    const blob = new Blob(captured, { type: mediaType });
    if (blob.size === 0) return null;

    return { base64: await toBase64(blob), mediaType: mediaType.split(';')[0] };
}

/** Aborts the recording and releases the microphone without producing audio. */
export function cancel() {
    clearAutoStop();
    if (recorder && recorder.state !== 'inactive') {
        recorder.onstop = null;
        recorder.stop();
    }
    recorder = null;
    chunks = [];
    releaseStream();
}

// ── Internals ────────────────────────────────────────────────────────────────

function clearAutoStop() {
    if (autoStopTimer) {
        clearTimeout(autoStopTimer);
        autoStopTimer = null;
    }
}

function releaseStream() {
    if (stream) {
        stream.getTracks().forEach(t => t.stop());
        stream = null;
    }
}

// FileReader rather than btoa(String.fromCharCode(...)) — the latter blows the call stack
// on recordings of any real length.
function toBase64(blob) {
    return new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onloadend = () => {
            const result = reader.result || '';
            const comma = result.indexOf(',');
            resolve(comma >= 0 ? result.slice(comma + 1) : '');
        };
        reader.onerror = () => reject(reader.error);
        reader.readAsDataURL(blob);
    });
}

function describeMicError(err) {
    switch (err && err.name) {
        case 'NotAllowedError':
        case 'SecurityError':
            return 'Akses mikrofon ditolak. Izinkan mikrofon di pengaturan browser.';
        case 'NotFoundError':
        case 'DevicesNotFoundError':
            return 'Mikrofon tidak ditemukan.';
        case 'NotReadableError':
            return 'Mikrofon sedang dipakai aplikasi lain.';
        default:
            return 'Tidak bisa mengakses mikrofon.';
    }
}
