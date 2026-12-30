using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Sales;
using Materia.Infrastructure.Ai;
using Microsoft.Extensions.Logging;

namespace Materia.Infrastructure.Sales;

/// <summary>
/// Speech-to-text via Groq's Whisper endpoint (OpenAI-compatible). Chosen because DeepSeek
/// has no audio API at all, and Whisper handles Indonesian — including the shop-floor mix of
/// Indonesian and local trade terms — far better than browser speech recognition.
///
/// The audio is forwarded in-memory and never written to disk or the database.
/// </summary>
public class GroqWhisperTranscriptionService(
    IHttpClientFactory httpClientFactory,
    IAiCredentialProvider credentials,
    IAiUsageRecorder usageRecorder,
    ILogger<GroqWhisperTranscriptionService> logger) : IAudioTranscriptionService
{
    private const string Endpoint = "https://api.groq.com/openai/v1/audio/transcriptions";
    private const string Model = "whisper-large-v3-turbo";

    /// <summary>Assumed length when the reply does not say how long the recording was.</summary>
    private const decimal FallbackAudioSeconds = 10m;

    /// <summary>A day. Anything longer is a faulty reply, not a cashier's recording.</summary>
    private const decimal MaxAudioSeconds = 86_400m;

    public async Task<string> TranscribeAsync(
        byte[] audio, string mediaType, CancellationToken ct = default)
    {
        if (audio.Length == 0)
            throw new InvalidOperationException("Audio recording is empty.");

        var apiKey = credentials.GetApiKey(AiProvider.Groq);

        var audioPart = new ByteArrayContent(audio);
        audioPart.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);

        using var form = new MultipartFormDataContent
        {
            { audioPart, "file", $"recording{ExtensionFor(mediaType)}" },
            { new StringContent(Model), "model" },
            // Pinning the language stops Whisper from mis-detecting short Indonesian clips
            // as Malay or English, which wrecks downstream matching.
            { new StringContent("id"), "language" },
            // The verbose form also reports the audio duration, which is what Groq bills.
            { new StringContent("verbose_json"), "response_format" },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var http = httpClientFactory.CreateClient(nameof(GroqWhisperTranscriptionService));
        var usage = new AiUsageEntry(
            AiFeature.VoiceTranscription, AiProvider.Groq, Model, AiOutcome.Unknown);
        var (status, body) = await http.SendMeteredAsync(request, usageRecorder, usage, ct);

        if (status is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices)
        {
            await usageRecorder.RecordAsync(usage with { Outcome = AiOutcome.Failed });
            throw new InvalidOperationException(
                $"Transcription failed ({(int)status}). {Summarize(body)}");
        }

        var audioSeconds = ReadAudioSeconds(body);
        if (audioSeconds is null)
            logger.LogWarning(
                "Groq reply carried no usable duration; the recording is assumed to be {Seconds} seconds long.",
                FallbackAudioSeconds);

        await usageRecorder.RecordAsync(usage with
        {
            Outcome = AiOutcome.Succeeded,
            AudioSeconds = audioSeconds ?? FallbackAudioSeconds,
        });

        // The caller may have given up while Groq was working; do not go on to pay for parsing.
        ct.ThrowIfCancellationRequested();

        return ExtractText(body);
    }

    /// <summary>The clip's <c>duration</c>, else where its last segment ends, else null.</summary>
    private static decimal? ReadAudioSeconds(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (ReadSeconds(root, "duration") is decimal duration) return duration;

            if (root.TryGetProperty("segments", out var segments)
                && segments.ValueKind == JsonValueKind.Array
                && segments.GetArrayLength() > 0
                && ReadSeconds(segments[segments.GetArrayLength() - 1], "end") is decimal end)
                return end;

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? ReadSeconds(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
            return null;

        decimal? seconds = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };

        return seconds is >= 0m and <= MaxAudioSeconds ? seconds : null;
    }

    private static string ExtractText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("text", out var text)
                ? text.GetString()?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    /// <summary>Keeps provider error text out of the cashier's face while staying diagnosable.</summary>
    private static string Summarize(string body)
        => body.Length <= 300 ? body : body[..300];

    private static string ExtensionFor(string mediaType) => mediaType switch
    {
        var m when m.Contains("webm", StringComparison.OrdinalIgnoreCase) => ".webm",
        var m when m.Contains("ogg", StringComparison.OrdinalIgnoreCase)  => ".ogg",
        var m when m.Contains("mp4", StringComparison.OrdinalIgnoreCase)  => ".mp4",
        var m when m.Contains("mpeg", StringComparison.OrdinalIgnoreCase) => ".mp3",
        _                                                                 => ".wav",
    };
}
