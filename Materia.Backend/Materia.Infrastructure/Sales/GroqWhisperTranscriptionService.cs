using System.Net.Http.Headers;
using System.Text.Json;
using Materia.Application.Contracts.Sales;
using Microsoft.Extensions.Configuration;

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
    IConfiguration configuration) : IAudioTranscriptionService
{
    private const string Endpoint = "https://api.groq.com/openai/v1/audio/transcriptions";
    private const string Model = "whisper-large-v3-turbo";

    public async Task<string> TranscribeAsync(
        byte[] audio, string mediaType, CancellationToken ct = default)
    {
        if (audio.Length == 0)
            throw new InvalidOperationException("Audio recording is empty.");

        var apiKey = configuration["Groq:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Groq:ApiKey is not configured.");

        var audioPart = new ByteArrayContent(audio);
        audioPart.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);

        using var form = new MultipartFormDataContent
        {
            { audioPart, "file", $"recording{ExtensionFor(mediaType)}" },
            { new StringContent(Model), "model" },
            // Pinning the language stops Whisper from mis-detecting short Indonesian clips
            // as Malay or English, which wrecks downstream matching.
            { new StringContent("id"), "language" },
            { new StringContent("json"), "response_format" },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var http = httpClientFactory.CreateClient(nameof(GroqWhisperTranscriptionService));
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Transcription failed ({(int)response.StatusCode}). {Summarize(body)}");

        return ExtractText(body);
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
