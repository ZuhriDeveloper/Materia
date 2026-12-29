using System.Net.Http.Json;

namespace Materia.WebUi.Services;

/// <summary>
/// Voice ordering for the PoS cashier. The server does transcription, line splitting, and
/// catalog matching in one call; nothing is added to the cart until the cashier confirms.
/// </summary>
public class VoiceOrderApiClient(HttpClient http)
{
    /// <summary>
    /// Sends a recording and gets back the transcript plus candidate products per spoken line.
    /// Returns an error message instead of throwing so the cashier flow degrades gracefully.
    /// </summary>
    public async Task<(VoiceOrderResult? Result, string? Error)> TranscribeAsync(
        string audioBase64, string mediaType, CancellationToken ct = default)
    {
        try
        {
            var response = await http.PostAsJsonAsync(
                "api/voice-order/transcribe", new { audioBase64, mediaType }, ct);

            return await ReadResultAsync(response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, "Tidak bisa menghubungi server. Periksa koneksi.");
        }
    }

    /// <summary>Re-matches an edited transcript without recording again.</summary>
    public async Task<(VoiceOrderResult? Result, string? Error)> MatchAsync(
        string transcript, CancellationToken ct = default)
    {
        try
        {
            var response = await http.PostAsJsonAsync(
                "api/voice-order/match", new { transcript }, ct);

            return await ReadResultAsync(response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, "Tidak bisa menghubungi server. Periksa koneksi.");
        }
    }

    /// <summary>
    /// Teaches the matcher what the cashier actually said for a product they picked by hand.
    /// Best-effort by design: a failure here must never interrupt a sale.
    /// </summary>
    public async Task LearnAliasAsync(Guid productId, string phrase, CancellationToken ct = default)
    {
        try
        {
            await http.PostAsJsonAsync("api/voice-order/aliases", new { productId, phrase }, ct);
        }
        catch
        {
            // Learning is an optimization, not part of the transaction.
        }
    }

    private static async Task<(VoiceOrderResult?, string?)> ReadResultAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<VoiceOrderResult>(ct), null);

        var problem = await response.Content.ReadFromJsonAsync<ApiError>(ct);
        return (null, problem?.Error ?? "Gagal memproses suara.");
    }

    private record ApiError(string? Error);
}

public record VoiceOrderResult(string Transcript, List<VoiceOrderLineDto> Items);

/// <param name="IsConfident">
/// True when the top candidate is strong enough to pre-select. The cashier confirms either
/// way — this only signals how much checking the line needs.
/// </param>
public record VoiceOrderLineDto(
    string SpokenName,
    decimal Quantity,
    string? Unit,
    List<VoiceMatchCandidateDto> Candidates,
    bool IsConfident);

// ── pos-voice.js interop contract ────────────────────────────────────────────
// Public (not nested in the component) so System.Text.Json can always construct them
// when deserializing the JS module's return values.

/// <summary>Result of <c>start()</c>: either recording began, or why it could not.</summary>
public record VoiceStartResult(bool Ok, string? Error);

/// <summary>Result of <c>stop()</c>: the captured audio, base64-encoded.</summary>
public record VoiceRecording(string Base64, string MediaType);

public record VoiceMatchCandidateDto(
    Guid ProductId,
    string Name,
    string Sku,
    string BaseUnit,
    decimal SalePrice,
    string? Barcode,
    int Score,
    string Strategy);
